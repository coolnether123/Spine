using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Spine.Harmony.Infrastructure;

namespace Spine.Harmony
{
    /// <summary>
    /// Guarded Harmony patch helpers used by ModAPI and mods.
    /// Use these wrappers when patch application should respect debug, dangerous, and struct-return safety settings.
    /// </summary>
    internal static class HarmonyUtil
    {
        /// <summary>
        /// Marks a Harmony patch class as debug-only.
        /// The patch is skipped unless debug patches are explicitly enabled.
        /// </summary>
        [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
        internal sealed class DebugPatchAttribute : Attribute
        {
            public string Key;
            public DebugPatchAttribute() { }
            public DebugPatchAttribute(string key) { Key = key; }
        }

        /// <summary>
        /// Marks a patch as intentionally high risk.
        /// Dangerous patches require explicit opt-in before <see cref="PatchAll(HarmonyLib.Harmony, Assembly, PatchOptions)"/> applies them.
        /// </summary>
        [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
        internal sealed class DangerousAttribute : Attribute
        {
            public string Reason;
            public DangerousAttribute() { }
            public DangerousAttribute(string reason) { Reason = reason; }
        }

        /// <summary>
        /// Safety and ordering options used while applying Harmony patches.
        /// </summary>
        internal sealed class PatchOptions
        {
            public bool AllowDebugPatches;
            public bool AllowDangerousPatches;
            public bool AllowStructReturns;
            public string[] Before;
            public string[] After;
            public int? Priority;
            public Action<object, string> OnResult;
        }

        private static readonly HashSet<string> SensitiveDeny = new HashSet<string>(StringComparer.Ordinal);

        public static void PatchAll(HarmonyLib.Harmony h, Assembly asm, PatchOptions options)
        {
            if (h == null || LegacyBcl.IsNull(asm)) return;
            if (options == null) options = new PatchOptions();

            foreach (var type in SafeTypes(asm))
            {
                PatchType(h, type, options);
            }
        }

        public static IList<MethodBase> PatchType(HarmonyLib.Harmony h, Type type, PatchOptions options)
        {
            if (h == null || LegacyBcl.IsNull(type)) return new MethodBase[0];
            if (options == null) options = new PatchOptions();

            try
            {
                if (!HasHarmonyPatchAttributes(type)) return new MethodBase[0];

                if (!options.AllowDebugPatches && HasDebugAttribute(type))
                {
                    options.OnResult?.Invoke((object)type, "skipped: DebugPatch not enabled");
                    return new MethodBase[0];
                }

                if (!options.AllowDangerousPatches && HasDangerousAttribute(type))
                {
                    options.OnResult?.Invoke((object)type, "skipped: Dangerous not enabled");
                    return new MethodBase[0];
                }

                var proc = new PatchClassProcessor(h, type);
                var patched = PatchWithOptions(proc, type, options);

                if (patched != null && patched.Count > 0)
                {
                    foreach (var m in patched)
                        options.OnResult?.Invoke((object)m, "patched");
                    return patched.Cast<MethodBase>().ToList();
                }

                options.OnResult?.Invoke((object)type, "no methods patched");
                return new MethodBase[0];
            }
            catch (Exception ex)
            {
                options.OnResult?.Invoke((object)type, "error: " + ex.Message);
                return new MethodBase[0];
            }
        }

        private static readonly FieldInfo PatchMethods =
            AccessTools.Field(typeof(PatchClassProcessor), "patchMethods");
        private static readonly FieldInfo AuxiliaryMethods =
            AccessTools.Field(typeof(PatchClassProcessor), "auxilaryMethods");
        private static readonly MethodInfo GetBulkMethods =
            AccessTools.Method(typeof(PatchClassProcessor), "GetBulkMethods");
        private static readonly FieldInfo PatchInfo =
            AccessTools.Field(typeof(PatchClassProcessor).Assembly.GetType("HarmonyLib.AttributePatch"), "info");
        private static readonly MethodInfo GetOriginalMethod =
            AccessTools.Method(typeof(PatchClassProcessor).Assembly.GetType("HarmonyLib.PatchTools"), "GetOriginalMethod");
        private static readonly MethodInfo GuardedTargets =
            AccessTools.Method(typeof(HarmonyUtil), nameof(ResolveGuardedTargets));

        [ThreadStatic]
        private static Func<IEnumerable<MethodBase>> resolveTargets;

        private static List<MethodInfo> PatchWithOptions(
            PatchClassProcessor processor, Type patchType, PatchOptions options)
        {
            if (LegacyBcl.IsNull(PatchMethods) || LegacyBcl.IsNull(AuxiliaryMethods) ||
                LegacyBcl.IsNull(GetBulkMethods) || LegacyBcl.IsNull(PatchInfo) ||
                LegacyBcl.IsNull(GetOriginalMethod))
                throw new NotSupportedException("This Harmony version cannot resolve guarded patch targets.");

            var patches = PatchMethods.GetValue(processor) as System.Collections.IEnumerable;
            var auxiliary = AuxiliaryMethods.GetValue(processor) as Dictionary<Type, MethodInfo>;
            if (patches == null || auxiliary == null)
                return processor.Patch();

            var attributes = new List<HarmonyMethod>();
            foreach (object patch in patches)
            {
                var info = (HarmonyMethod)PatchInfo.GetValue(patch);
                if (options.Before != null) info.before = options.Before;
                if (options.After != null) info.after = options.After;
                if (options.Priority.HasValue) info.priority = options.Priority.Value;
                attributes.Add(info);
            }

            var bulkHook = typeof(HarmonyTargetMethods);
            var singleHook = typeof(HarmonyTargetMethod);
            auxiliary.TryGetValue(bulkHook, out MethodInfo originalBulk);
            auxiliary.TryGetValue(singleHook, out MethodInfo originalSingle);

            // HarmonyPatchAll bypasses target hooks and resolves a static list.
            if (patchType.IsDefined(typeof(HarmonyPatchAll), true))
            {
                ValidateTargets(patchType, (List<MethodBase>)GetBulkMethods.Invoke(processor, null), options);
                ValidateAttributeTargets(patchType, attributes, options);
                return processor.Patch();
            }

            // Interpose on the processor's own target hook so it runs after
            // HarmonyPrepare and lets Harmony invoke the original hook once.
            var previousResolver = resolveTargets;
            resolveTargets = () =>
            {
                RestoreTargetHook(auxiliary, bulkHook, originalBulk);
                RestoreTargetHook(auxiliary, singleHook, originalSingle);
                var targets = (List<MethodBase>)GetBulkMethods.Invoke(processor, null);
                ValidateTargets(patchType, targets, options);
                ValidateAttributeTargets(patchType, attributes, options);
                return targets;
            };
            auxiliary[bulkHook] = GuardedTargets;
            auxiliary.Remove(singleHook);
            try
            {
                return processor.Patch();
            }
            finally
            {
                resolveTargets = previousResolver;
            }
        }

        private static IEnumerable<MethodBase> ResolveGuardedTargets()
        {
            return resolveTargets();
        }

        private static void RestoreTargetHook(
            Dictionary<Type, MethodInfo> auxiliary, Type hook, MethodInfo original)
        {
            if (LegacyBcl.IsNull(original)) auxiliary.Remove(hook);
            else auxiliary[hook] = original;
        }

        private static void ValidateAttributeTargets(
            Type patchType, IEnumerable<HarmonyMethod> attributes, PatchOptions options)
        {
            foreach (HarmonyMethod attribute in attributes)
            {
                var target = (MethodBase)GetOriginalMethod.Invoke(null, new object[] { attribute });
                if (LegacyBcl.IsNotNull(target))
                    ValidateTarget(patchType, target, options);
            }
        }

        private static void ValidateTargets(Type patchType, IEnumerable<MethodBase> targets, PatchOptions options)
        {
            foreach (var target in targets)
                ValidateTarget(patchType, target, options);
        }

        private static void ValidateTarget(Type patchType, MethodBase target, PatchOptions options)
        {
            if (HasDangerousAttribute(patchType)) return;
            if (!options.AllowDangerousPatches && SensitiveDeny.Contains(TargetKey(target)))
            {
                options.OnResult?.Invoke(target, "skipped: sensitive target requires [Dangerous]");
                throw new InvalidOperationException("Sensitive target requires [Dangerous].");
            }
            if (!options.AllowStructReturns && IsStructReturn(target))
            {
                options.OnResult?.Invoke(target, "skipped: struct-return target not allowed");
                throw new InvalidOperationException("Struct-return target not allowed.");
            }
        }

        public static bool IsStructReturn(MethodBase m)
        {
            var mi = m as MethodInfo;
            if (LegacyBcl.IsNull(mi)) return false;
            try { return mi.ReturnType.IsValueType && !mi.ReturnType.IsPrimitive && !mi.ReturnType.IsEnum &&
                    mi.ReturnType != typeof(void); }
            catch (Exception ex) { MMLog.WarnOnce("HarmonyUtil.IsStructReturn", "Error checking for struct return: " + ex.Message); return false; }
        }

        private static string TargetKey(MethodBase mb)
        {
            try { return mb.DeclaringType.FullName + "." + mb.Name; }
            catch (Exception ex) { MMLog.WarnOnce("HarmonyUtil.TargetKey", "Error getting target key: " + ex.Message); return "<unknown>"; }
        }

        public static IEnumerable<Type> SafeTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException rtle) { return rtle.Types.Where(t => LegacyBcl.IsNotNull(t)); }
            catch (Exception ex) { MMLog.WarnOnce("HarmonyUtil.SafeTypes", "Error getting types from assembly: " + ex.Message); return Enumerable.Empty<Type>(); }
        }

        public static bool HasHarmonyPatchAttributes(Type t)
        {
            try
            {
                if (LegacyBcl.IsNull(t))
                    return false;

                if (CustomAttributeData.GetCustomAttributes(t).Any(a => HasHarmonyAttributeName(GetAttributeTypeName(a))))
                    return true;

                var methods = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                return methods.Any(m => CustomAttributeData.GetCustomAttributes(m).Any(a => HasHarmonyAttributeName(GetAttributeTypeName(a))));
            }
            catch (Exception ex)
            {
                if (!(ex is ReflectionTypeLoadException) && !(ex is TypeLoadException) && !(ex is FileNotFoundException))
                    MMLog.WarnOnce("HarmonyUtil.HasHarmonyPatchAttributes", "Error checking for Harmony attributes: " + ex.Message);
                return false;
            }
        }

        private static bool HasHarmonyAttributeName(string fullName)
        {
            return !string.IsNullOrEmpty(fullName) && fullName.StartsWith("HarmonyLib.Harmony", StringComparison.Ordinal);
        }

        private static string GetAttributeTypeName(CustomAttributeData attribute)
        {
            try
            {
                if (attribute == null)
                    return null;

                // .NET 3.5 does not expose CustomAttributeData.AttributeType.
                // Constructor.DeclaringType is the compatible path for this target.
                if (LegacyBcl.IsNotNull(attribute.Constructor) && LegacyBcl.IsNotNull(attribute.Constructor.DeclaringType))
                    return attribute.Constructor.DeclaringType.FullName;
            }
            catch
            {
            }

            return null;
        }

        public static bool HasDebugAttribute(Type t)
        {
            return HasAttribute<DebugPatchAttribute>(t);
        }

        public static bool HasDangerousAttribute(Type t)
        {
            return HasAttribute<DangerousAttribute>(t);
        }

        private static bool HasAttribute<T>(Type t) where T : Attribute
        {
            try { return t.GetCustomAttributes(typeof(T), false).FirstOrDefault() != null; }
            catch (Exception ex) { MMLog.WarnOnce("HarmonyUtil.HasAttribute", "Error checking for attribute: " + ex.Message); return false; }
        }

    }
}

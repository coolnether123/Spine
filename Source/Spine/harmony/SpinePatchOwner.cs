using System;
using System.Globalization;

namespace Spine.Harmony.Infrastructure
{
    internal static class SpinePatchOwner
    {
        private static readonly string CopyId = CreateCopyId();

        internal static string For(string service) => service + "." + CopyId;

        private static string CreateCopyId()
        {
            var module = typeof(SpinePatchOwner).Module;
            uint pathHash = 2166136261;
            foreach (char character in module.Assembly.Location ?? string.Empty)
                pathHash = unchecked((pathHash ^ character) * 16777619);
            string id = module.ModuleVersionId.ToString("N") + "." + pathHash.ToString("x8", CultureInfo.InvariantCulture);

            // The same file can be loaded in more than one assembly load context.
            var domain = AppDomain.CurrentDomain;
            string key = string.Intern("CoolNether123.Spine.HarmonyCopy." + id);
            lock (key)
            {
                int copy = domain.GetData(key) is int previous ? previous + 1 : 0;
                domain.SetData(key, copy);
                return copy == 0 ? id : id + "." + copy.ToString(CultureInfo.InvariantCulture);
            }
        }
    }
}

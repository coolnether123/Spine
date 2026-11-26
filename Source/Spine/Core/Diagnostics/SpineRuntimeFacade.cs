using System;

namespace Spine.Api
{
    internal sealed class SpineRuntimeFacade : ISpineRuntimeFacade
    {
        internal static readonly SpineRuntimeFacade Instance =
            new SpineRuntimeFacade();

        private static readonly SpineApiDescriptor CurrentDescriptor =
            new SpineApiDescriptor(
                "CoolNether123.Spine",
                new SemanticVersion(1, 2, 0),
                SpineCapability.BoundedCaches |
                SpineCapability.Settings |
                SpineCapability.HarmonyPatching |
                SpineCapability.TooltipSizing |
                SpineCapability.ContextualSettings |
                SpineCapability.ModSettingsPages |
                SpineCapability.SettingsSchema |
                SpineCapability.SettingsPreviewTransactions);

        private SpineRuntimeFacade()
        {
        }

        public SpineApiDescriptor Descriptor
        {
            get
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name == "Spine.Transpilers" &&
                        assembly.GetType("Spine.Harmony.FluentTranspiler", false) != null)
                    {
                        return new SpineApiDescriptor(CurrentDescriptor.ApiId, CurrentDescriptor.Version,
                            CurrentDescriptor.Capabilities | SpineCapability.FluentTranspilers);
                    }
                }
                return CurrentDescriptor;
            }
        }

        public SpineCompatibilityResult Check(
            SpineRequirement requirement)
        {
            SpineApiDescriptor descriptor = Descriptor;
            var missing = requirement.RequiredCapabilities &
                ~descriptor.Capabilities;
            if (descriptor.Version < requirement.MinimumVersion)
            {
                return new SpineCompatibilityResult(
                    false,
                    missing,
                    requirement.ConsumerId + " requires Spine API " +
                    requirement.MinimumVersion + " or newer; loaded " +
                    descriptor.Version + ".");
            }

            if (missing != SpineCapability.None)
            {
                return new SpineCompatibilityResult(
                    false,
                    missing,
                    requirement.ConsumerId +
                    " requires unavailable Spine capabilities: " +
                    missing + ". Loaded Spine " +
                    descriptor.Version + " advertises " +
                    descriptor.Capabilities + ".");
            }

            return new SpineCompatibilityResult(
                true,
                SpineCapability.None,
                requirement.ConsumerId + " requirements are satisfied by " +
                "Spine " + descriptor.Version + ".");
        }

        public void Require(SpineRequirement requirement)
        {
            var result = Check(requirement);
            if (!result.IsCompatible)
            {
                throw new NotSupportedException(result.Detail);
            }
        }
    }
}

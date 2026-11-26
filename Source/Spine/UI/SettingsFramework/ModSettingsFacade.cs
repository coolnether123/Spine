using System;
using System.Collections.Generic;
using Spine.Api;
using Spine.UI.ContextualSettings;
using UnityEngine;
using Verse;

namespace Spine.UI.SettingsFramework
{
    public sealed class ModSettingsPageOptions
    {
        public float RowHeight { get; set; } = 32f;
        public Action<SettingsListDrawer, object> ConfigureDrawer { get; set; }
        public Action<SettingsListDrawer, object> PrepareDrawer { get; set; }
        public Func<Rect, object, Rect> PrepareContentRect { get; set; }
        public Func<object, SettingsViewMode> ReadViewMode { get; set; }
        public Action<object, SettingsViewMode> WriteViewMode { get; set; }
        internal Vector2 ScrollPosition { get; set; }
    }

    public interface IModSettingsPage : IDisposable
    {
        IContextualSettingsLease ContextualSettings { get; }

        void Draw(Rect rect);
    }

    public interface IModSettingsFacade
    {
        SpineApiDescriptor Descriptor { get; }

        IModSettingsPage Acquire(
            string consumerId,
            Mod mod,
            object settingsObject,
            IReadOnlyList<SettingDefinition> definitions,
            Action writeSettings,
            ModSettingsPageOptions options = null);

        void Scribe(
            object settingsObject,
            IReadOnlyList<SettingDefinition> definitions);

        IReadOnlyCollection<string> ApplyPreferenceDefaults(
            object settingsObject,
            IReadOnlyList<SettingDefinition> definitions);

        void NotifyPreferenceChanges(
            object settingsObject,
            IReadOnlyList<SettingDefinition> definitions,
            IEnumerable<string> changedFields = null);

        string EffectiveScribeKey(SettingDefinition definition);
    }

    internal sealed class ModSettingsFacade : IModSettingsFacade
    {
        internal static readonly ModSettingsFacade Instance =
            new ModSettingsFacade();

        private static readonly SpineApiDescriptor CurrentDescriptor =
            new SpineApiDescriptor(
                "CoolNether123.Spine.ModSettingsPages",
                new SemanticVersion(1, 2, 0),
                SpineCapability.Settings |
                SpineCapability.ContextualSettings |
                SpineCapability.ModSettingsPages |
                SpineCapability.SettingsSchema |
                SpineCapability.SettingsPreviewTransactions);

        private ModSettingsFacade()
        {
        }

        public SpineApiDescriptor Descriptor => CurrentDescriptor;

        public IModSettingsPage Acquire(
            string consumerId,
            Mod mod,
            object settingsObject,
            IReadOnlyList<SettingDefinition> definitions,
            Action writeSettings,
            ModSettingsPageOptions options = null)
        {
            if (LegacyBcl.IsNullOrWhiteSpace(consumerId))
            {
                throw new ArgumentException(
                    "A settings-page consumer identifier is required.",
                    nameof(consumerId));
            }

            if (mod == null)
            {
                throw new ArgumentNullException(nameof(mod));
            }

            if (settingsObject == null)
            {
                throw new ArgumentNullException(nameof(settingsObject));
            }

            if (definitions == null)
            {
                throw new ArgumentNullException(nameof(definitions));
            }

            SettingsPreparation.Prepare(settingsObject, definitions);

            var pageOptions = options ?? new ModSettingsPageOptions();
            if (float.IsNaN(pageOptions.RowHeight) ||
                float.IsInfinity(pageOptions.RowHeight) ||
                pageOptions.RowHeight <= 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    "Settings row height must be finite and positive.");
            }

            var drawer = new SettingsListDrawer(
                new SettingsHierarchy(definitions))
            {
                RequireContextualBinding = true,
                ContextualHintLabel = Translate("Spine_Settings_UI_ContextualHint", "Tip: {0} anything this mod shows in game to jump straight to its setting."),
                ContextualHintTooltip = Translate("Spine_Settings_UI_ContextualHint_Tooltip", "Click to change this shortcut. Pick another option if Alt-click is taken by your desktop (some Linux desktops use it to move windows) or by another mod."),
                ContextualGestureCurrentFormat = Translate("Spine_Settings_UI_Gesture_Current", "{0} (current)"),
                ContextualGestureLabels = new[] {
                    Translate("Spine_Settings_UI_Gesture_AltClick", "Alt-click"),
                    Translate("Spine_Settings_UI_Gesture_CtrlShiftClick", "Ctrl+Shift-click"),
                    Translate("Spine_Settings_UI_Gesture_MiddleClick", "Middle-click")
                },
                RowHeight = pageOptions.RowHeight,
                SimpleLabel = Translate("Spine_Settings_UI_Simple", "Simple"),
                AdvancedLabel = Translate(
                    "Spine_Settings_UI_Advanced",
                    "Advanced"),
                NoResultsLabel = Translate(
                    "Spine_Settings_UI_NoResults",
                    "No settings match"),
                ResetToDefaultLabel = Translate(
                    "Spine_Settings_UI_ResetToDefault",
                    "Reset to default"),
                EditColorLabel = Translate(
                    "Spine_Settings_UI_EditColor",
                    "Edit"),
                GetLabel = definition => Translate(
                    definition?.LabelKey,
                    definition?.Label),
                GetTooltip = definition => Translate(
                    definition?.TooltipKey,
                    definition?.Tooltip)
            };
            pageOptions.ConfigureDrawer?.Invoke(drawer, settingsObject);
            drawer.ScrollPosition = pageOptions.ScrollPosition;

            IContextualSettingsLease contextualSettings =
                ContextualSettingsService.Instance.Acquire(
                    consumerId,
                    mod,
                    drawer,
                    settingsObject);
            return new ModSettingsPage(
                consumerId,
                drawer,
                settingsObject,
                writeSettings,
                contextualSettings,
                pageOptions);
        }

        public void Scribe(
            object settingsObject,
            IReadOnlyList<SettingDefinition> definitions)
        {
            if (settingsObject == null)
            {
                throw new ArgumentNullException(nameof(settingsObject));
            }

            if (definitions == null)
            {
                throw new ArgumentNullException(nameof(definitions));
            }

            SettingsScribe.ScribeAll(settingsObject, definitions);
        }

        public IReadOnlyCollection<string> ApplyPreferenceDefaults(
            object settingsObject,
            IReadOnlyList<SettingDefinition> definitions)
        {
            return SettingsScribe.ApplyPreferenceDefaults(
                settingsObject,
                definitions);
        }

        public void NotifyPreferenceChanges(
            object settingsObject,
            IReadOnlyList<SettingDefinition> definitions,
            IEnumerable<string> changedFields = null)
        {
            SettingsScribe.NotifyPreferenceChanges(
                settingsObject,
                definitions,
                changedFields);
        }

        public string EffectiveScribeKey(SettingDefinition definition)
        {
            return SettingsScribe.EffectiveScribeKey(definition);
        }

        private static string Translate(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key))
            {
                return fallback ?? string.Empty;
            }

            return key.CanTranslate()
                ? key.Translate().ToString()
                : fallback ?? key;
        }

        private sealed class ModSettingsPage : IModSettingsPage
        {
            private readonly SettingsListDrawer drawer;
            private readonly object settingsObject;
            private readonly Action writeSettings;
            private readonly ModSettingsPageOptions options;
            private readonly string viewModeKey;
            private SettingsViewMode storedViewMode;
            private SettingsViewMode viewMode;
            private IContextualSettingsLease contextualSettings;

            internal ModSettingsPage(
                string consumerId,
                SettingsListDrawer drawer,
                object settingsObject,
                Action writeSettings,
                IContextualSettingsLease contextualSettings,
                ModSettingsPageOptions options)
            {
                this.drawer = drawer;
                this.settingsObject = settingsObject;
                this.writeSettings = writeSettings;
                this.contextualSettings = contextualSettings;
                this.options = options;
                viewModeKey = SpineUiPreferenceKeys.ViewMode(consumerId);
                storedViewMode = options.ReadViewMode == null || options.WriteViewMode == null
                    ? SpineUiPreferenceKeys.DecodeViewMode(SpineUiPreferenceStore.GetInt(viewModeKey, 0))
                    : SettingsViewMode.Simple;
                viewMode = options.ReadViewMode == null ? storedViewMode : SettingsViewMode.Simple;
            }

            public IContextualSettingsLease ContextualSettings =>
                contextualSettings;

            public void Draw(Rect rect)
            {
                options.PrepareDrawer?.Invoke(drawer, settingsObject);
                Rect contentRect = options.PrepareContentRect == null
                    ? rect
                    : options.PrepareContentRect(rect, settingsObject);
                SettingsViewMode activeViewMode = options.ReadViewMode == null
                    ? viewMode
                    : options.ReadViewMode(settingsObject);
                SettingsViewMode previousMode = activeViewMode;
                drawer.Draw(
                    contentRect,
                    settingsObject,
                    ref activeViewMode,
                    writeSettings);
                if (options.WriteViewMode == null && activeViewMode != storedViewMode &&
                    (activeViewMode == SettingsViewMode.Simple || activeViewMode == SettingsViewMode.Advanced))
                {
                    SpineUiPreferenceStore.SetInt(viewModeKey, SpineUiPreferenceKeys.EncodeViewMode(activeViewMode));
                    storedViewMode = activeViewMode;
                }
                viewMode = activeViewMode;
                if (activeViewMode != previousMode) options.WriteViewMode?.Invoke(settingsObject, activeViewMode);
                options.ScrollPosition = drawer.ScrollPosition;
            }

            public void Dispose()
            {
                IContextualSettingsLease lease = contextualSettings;
                contextualSettings = null;
                lease?.Dispose();
            }
        }
    }
}

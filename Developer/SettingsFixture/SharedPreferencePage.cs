using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SpineSettingsFixture
{
    // Exercise a second consumer of the loaded provider in a Faction Lens-only lane.
    public sealed class SharedPreferencePage : Mod
    {
        private object page;
        private MethodInfo draw;

        public SharedPreferencePage(ModContentPack content) : base(content) { }

        public override string SettingsCategory() => "Spine settings developer fixture";

        public override void DoSettingsWindowContents(Rect rect)
        {
            if (page == null)
            {
                var api = AccessTools.TypeByName("Spine.Api.SpineApi");
                var facade = api.GetProperty("Settings").GetValue(null);
                var type = AccessTools.TypeByName("Spine.UI.SettingsFramework.SettingDefinition");
                var header = Activator.CreateInstance(type);
                type.GetField("Id").SetValue(header, "fixture.header");
                type.GetField("Label").SetValue(header, "Fixture settings");
                var kind = type.GetField("Type");
                kind.SetValue(header, Enum.Parse(kind.FieldType, "Header"));
                var definitions = Array.CreateInstance(type, 1);
                definitions.SetValue(header, 0);
                page = facade.GetType().GetMethod("Acquire").Invoke(facade, new object[] {
                    "CoolNether123.Dev.SpineSettingsFixture", this, GetSettings<FixtureSettings>(),
                    definitions, new Action(WriteSettings), null
                });
                draw = page.GetType().GetMethod("Draw");
            }

            draw.Invoke(page, new object[] { rect });
        }
    }

    public sealed class FixtureSettings : ModSettings { }
}

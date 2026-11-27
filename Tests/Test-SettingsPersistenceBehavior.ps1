#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$framework = "$PSScriptRoot/../Source/Spine/UI/SettingsFramework"
$drawer = Get-Content -Raw "$framework/SettingsListDrawer.cs"
$store = [regex]::Match($drawer, '(?ms)^    internal static class SpineUiPreferenceStore\r?\n.*?^    }')
if (!$store.Success) { throw 'Missing production preference store.' }
$scribe = Get-Content -Raw "$framework/SettingsScribe.cs"
$scribeClass = $scribe.Substring($scribe.IndexOf('    public static class SettingsScribe'))
$scribeClass = $scribeClass.Substring(0, $scribeClass.TrimEnd().LastIndexOf('}'))

# Only filesystem and Scribe endpoints are supplied by the fixture.
Add-Type -TypeDefinition (@'
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Xml;
using Verse;

namespace Verse
{
    internal static class Log
    {
        internal static int Warnings;
        internal static void Warning(string message) => Warnings++;
    }
    internal static class GenFilePaths { internal static string ConfigFolderPath; }
    internal static class Scribe_Values
    {
        internal static readonly Dictionary<string, object> Stored = new Dictionary<string, object>();
        internal static readonly Dictionary<string, object> Defaults = new Dictionary<string, object>();
        public static void Look<T>(ref T field, string key, T fallback, bool forceSave = false)
        {
            Defaults[key] = fallback;
            field = Stored.TryGetValue(key, out object value) ? (T)value : fallback;
        }
    }
}

public static class SettingsPersistenceFixture
{
    internal static class LegacyBcl
    {
        internal static bool IsNull(object value) => value == null;
        internal static IDisposable Enter(object sync)
        {
            Monitor.Enter(sync);
            return new LockScope(sync);
        }
        sealed class LockScope : IDisposable
        {
            readonly object sync;
            internal LockScope(object sync) { this.sync = sync; }
            public void Dispose() => Monitor.Exit(sync);
        }
    }
    internal static class LegacyReadOnlyCollections
    {
        internal static IReadOnlyList<T> WrapList<T>(IEnumerable<T> values) => values.ToArray();
        internal static IReadOnlyCollection<T> WrapCollection<T>(IEnumerable<T> values) => values.ToArray();
    }
    internal enum ContextualGesture { Alt }
    internal static class ContextualGesturePolicy { internal static ContextualGesture FromStored(int choice) => (ContextualGesture)choice; }
    internal static class SpineUiPreferenceKeys { internal const string Gesture = "Fixture.Gesture"; }
    public enum SettingClassification { Preference, State }
    public sealed class SettingDefinition
    {
        public SettingClassification Classification { get; set; }
        public bool DisableAutoScribe { get; set; }
        public string FieldName { get; set; }
        public string ScribeKey { get; set; }
        public object DefaultValue { get; set; }
        public object ScribeDefaultOverride { get; set; }
        public Action<object> OnChanged { get; set; }
    }
    internal static class SettingsPreparation
    {
        internal static void Prepare(object settings, IReadOnlyList<SettingDefinition> definitions) {}
    }
    public enum Mode { First, Second }
    public sealed class Consumer
    {
        public int Count = 7;
        public bool Enabled = true;
        public Mode Choice = Mode.Second;
    }

    static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Run(string configuration)
    {
        GenFilePaths.ConfigFolderPath = configuration;
        string path = Path.Combine(configuration, "CoolNether123.Spine.Preferences.xml");
        const string broken = "<preferences><incomplete";
        File.WriteAllText(path, broken);
        Require(SpineUiPreferenceStore.GetInt("other", -1) == -1, "A corrupt file did not use the fallback.");
        File.WriteAllText(path, "<preferences><entry key='other' value='9'/></preferences>");
        Require(SpineUiPreferenceStore.GetInt("other", -2) == -2, "The read path retried a failed file.");
        Func<Mutex> unavailable = () => throw new PlatformNotSupportedException("Named mutex unavailable");
        SpineUiPreferenceStore.SetInt("rail", 2, unavailable);
        var document = new XmlDocument();
        document.Load(path);
        Require(document.SelectSingleNode("/preferences/entry[@key='other']/@value").Value == "9", "Fallback dropped an existing key.");
        Require(document.SelectSingleNode("/preferences/entry[@key='rail']/@value").Value == "2", "Fallback did not write to disk.");
        Require(SpineUiPreferenceStore.GetInt("rail", 0) == 2, "Fallback did not update the cache.");

        File.WriteAllText(path, broken);
        SpineUiPreferenceStore.SetInt("rail", 3, unavailable);
        Require(File.ReadAllText(path) == broken, "A failed disk read overwrote the existing store.");
        Require(SpineUiPreferenceStore.GetInt("rail", 0) == 3, "Failed disk merge lost the session setting.");
        Require(Log.Warnings == 1, "Repeated filesystem and mutex failures logged more than once.");

        var definitions = new[] {
            new SettingDefinition { FieldName = "Count", ScribeKey = "count", DefaultValue = 10f },
            new SettingDefinition { FieldName = "Enabled", DefaultValue = "true" },
            new SettingDefinition { FieldName = "Choice", DefaultValue = Mode.First, ScribeDefaultOverride = 1 }
        };
        var consumer = new Consumer { Count = 0, Enabled = false, Choice = Mode.First };
        Scribe_Values.Stored["count"] = 12;
        SettingsScribe.ScribeAll(consumer, definitions);
        Require((int)Scribe_Values.Defaults["count"] == 7, "Mismatched numeric default did not use the pristine field.");
        Require(consumer.Count == 12, "Fallback lost a saved value.");
        Require(consumer.Enabled, "Missing bool used a mismatched default.");
        Require(consumer.Choice == Mode.Second, "Mismatched enum override did not use the pristine enum.");
    }
'@ + $store.Value + $scribeClass + '}')
$temporary = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('spine-preferences-' + [guid]::NewGuid()))
try {
    [SettingsPersistenceFixture]::Run($temporary.FullName)
} finally {
    Remove-Item -LiteralPath (Join-Path $temporary.FullName 'CoolNether123.Spine.Preferences.xml') -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $temporary.FullName
}
'PASS: preference persistence with unavailable mutex and failed disk merge, plus Scribe type fallback (12 assertions).'

#requires -Version 7.0
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$drawer = Get-Content -Raw (Join-Path $root 'Source/Spine/UI/SettingsFramework/SettingsListDrawer.cs')
function MethodSource([string]$name) {
    $match = [regex]::Match($drawer, "(?ms)^        private (?:bool|void) $name\(.*?^        }")
    if (-not $match.Success) { throw "Missing production method: $name" }
    $match.Value
}
$methods = @('TryHandleSearchResultDoubleClick', 'JumpToSetting', 'ClearSearch') |
    ForEach-Object { MethodSource $_ }
$constants = [regex]::Matches($drawer, 'private const float SearchResultDoubleClick\w+ = [^;]+;').Value
$inputDispatch = [regex]::Match($drawer, '(?ms)^                    Event evt = Event.current;.*?^                        TryHandleSearchResultDoubleClick\(rowRect, def, settingsObject, viewMode, rect.height\);')
$rowDispatch = [regex]::Match($drawer, '(?ms)^                    DrawFocusedSettingHighlight\(rowRect, def, depths\[i\]\);\s*DrawSettingRow\(rowRect,.*?^                        _measuredRows.SuppressionHeights\[i\], pointerInList, _drawnNumericControls\);')
if (-not $inputDispatch.Success -or -not $rowDispatch.Success -or
    $inputDispatch.Value -notmatch 'if \(!generated && isSearching && pointerInList\)') {
    throw 'Missing search-aware production row dispatch.'
}

# Execute the production dispatch and gesture with deterministic event, clock,
# control, and navigation adapters. No Unity native runtime is required.
Add-Type -TypeDefinition (@'
using System;
public sealed class SettingsSearchClickTests
{
    enum EventType { MouseDown, MouseUp, Repaint, Used }
    enum SettingsViewMode { All }
    struct Vector2 {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static float Distance(Vector2 a, Vector2 b) {
            return (float)Math.Sqrt((a.x-b.x)*(a.x-b.x)+(a.y-b.y)*(a.y-b.y));
        }
    }
    struct Rect {
        public float height;
        public bool Contains(Vector2 p) { return p.x >= 0 && p.x < 100 && p.y >= 0 && p.y < height; }
    }
    sealed class Event {
        public static Event current;
        public EventType type;
        public int button, clickCount;
        public Vector2 mousePosition;
        public void Use() { type = EventType.Used; }
    }
    static class Time { public static float realtimeSinceStartup; }
    sealed class SettingDefinition { public string Id; public object HeaderColor; }
    enum SettingsHeadingStyle { Tree }
    static class SettingsDocument {
        public static SettingsHeadingStyle HeadingStyle(bool enabled, Section heading, int depth) => SettingsHeadingStyle.Tree;
    }
    sealed class Section { public string HeadingLabel; }
    sealed class MeasuredRows { public float[] SuppressionHeights = { 0f }; }
    readonly MeasuredRows _measuredRows = new MeasuredRows();
    readonly object _drawnNumericControls = new object();
    sealed class SettingsSearchWidget {
        public bool ResetCalled, UnfocusCalled;
        public void Reset() { ResetCalled = true; }
        public void Unfocus() { UnfocusCalled = true; }
    }
    sealed class ContextualSettingsTarget {
        public string Id;
        public static ContextualSettingsTarget Exact(string id) { return new ContextualSettingsTarget { Id = id }; }
    }
    sealed class Settings { public bool Enabled; public int Saves; }
    string _lastSearchClickSettingId;
    float _lastSearchClickTime = -1f;
    Vector2 _lastSearchClickPosition;
    string _searchQuery = "target";
    readonly SettingsSearchWidget _searchWidget = new SettingsSearchWidget();
    readonly Settings settings = new Settings();
    readonly SettingDefinition target = new SettingDefinition { Id = "target", HeaderColor = null };
    string focusedId;
    const string GeneratedHeading = "Generated heading";
    object navigatedSettings;
    int jumps, interactions, edits, callbacks;
    Action<SettingDefinition, object> OnSettingInteracted;

    void PrepareContextNavigation(ContextualSettingsTarget destination, object settingsObject) {
        focusedId = destination.Id;
        navigatedSettings = settingsObject;
        jumps++;
        ClearSearch();
    }
    void DrawFocusedSettingHighlight(Rect row, SettingDefinition def, int depth) { }
    string GetSettingLabel(SettingDefinition def) { return def.Id; }
    void DrawSettingRow(Rect row, SettingDefinition def, object state, bool disabled,
        object suppression, int depth, object color, Action changed, string label,
        SettingsHeadingStyle? style, float suppressionHeight, bool pointerInList, object drawnNumericControls) {
        if (label == GeneratedHeading) return;
        var evt = Event.current;
        if (!disabled && pointerInList && evt != null && evt.type == EventType.MouseDown &&
            evt.button == 0 && row.Contains(evt.mousePosition)) {
            settings.Enabled = !settings.Enabled;
            edits++;
            changed();
            evt.Use();
        }
    }
    void Draw(bool isSearching, SettingDefinition def, bool generated = false) {
        var rect = new Rect { height = 300 };
        var rowRect = new Rect { height = 32 };
        object settingsObject = settings;
        var viewMode = SettingsViewMode.All;
        bool pointerInList = true, disabled = false;
        object suppression = null;
        int i = 0;
        int[] depths = { 0 };
        object[] sectionColors = { null };
        var heading = generated ? new Section { HeadingLabel = GeneratedHeading } : null;
        bool pixelScroll = true;
        Action onSettingsChanged = () => { callbacks++; settings.Saves++; };
        OnSettingInteracted = (definition, state) => { interactions++; };
'@ + $inputDispatch.Value + "`n" + $rowDispatch.Value + @'
    }
    bool Gesture() {
        return TryHandleSearchResultDoubleClick(new Rect { height = 32 }, target,
            settings, SettingsViewMode.All, 300);
    }
    static void Input(float time, int count = 1, float x = 10, float y = 10,
        int button = 0, EventType type = EventType.MouseDown) {
        Time.realtimeSinceStartup = time;
        Event.current = new Event { type = type, button = button, clickCount = count,
            mousePosition = new Vector2(x, y) };
    }
    static int assertions;
    static void Require(bool condition, string message) {
        assertions++;
        if (!condition) throw new Exception(message);
    }
    public static string Run() {
        var test = new SettingsSearchClickTests();
        Input(1);
        Require(!test.Gesture(), "first click must not jump");
        Require(Event.current.type == EventType.MouseDown, "first click must remain available to the row control");

        test = new SettingsSearchClickTests();
        Input(1);
        test.Draw(true, test.target);
        Require(test.settings.Enabled && test.edits == 1 && test.callbacks == 1 && test.settings.Saves == 1,
            "first search click must edit, notify, and persist once in the same event");
        Require(test.interactions == 1 && test.jumps == 0, "first click interaction callback without navigation");
        Input(1.125f, 2);
        test.Draw(true, test.target);
        Require(test.jumps == 1 && test.focusedId == test.target.Id && ReferenceEquals(test.navigatedSettings, test.settings),
            "confirmed double click must navigate to the exact target with the same settings");
        Require(Event.current.type == EventType.Used && test.edits == 1 && test.callbacks == 1 && test.settings.Saves == 1,
            "jump must consume the event without a second control edit or save");
        Require(test.interactions == 2, "double click preserves the row interaction callback");

        test = new SettingsSearchClickTests();
        Input(1); test.Draw(true, test.target, generated: true);
        Input(1.125f, 2); test.Draw(true, test.target, generated: true);
        Require(test.interactions == 0 && test.jumps == 0 && test.edits == 0,
            "generated navigation headings must be inert during search");

        test = new SettingsSearchClickTests();
        Input(1); test.Draw(false, test.target);
        Input(1.125f, 2); test.Draw(false, test.target);
        Require(test.edits == 2 && test.jumps == 0, "ordinary rows must retain both control clicks");

        foreach (string scenario in new[] { "different target", "slow", "moved", "single count", "triple count", "clear search" }) {
            test = new SettingsSearchClickTests();
            Input(1); test.Draw(true, test.target);
            if (scenario == "clear search") test.ClearSearch();
            var next = scenario == "different target" ? new SettingDefinition { Id = "other" } : test.target;
            Input(scenario == "slow" ? 1.5f : 1.125f,
                scenario == "single count" ? 1 : scenario == "triple count" ? 3 : 2,
                scenario == "moved" ? 16 : 10);
            test.Draw(true, next);
            Require(test.edits == 2 && test.jumps == 0 && test.callbacks == 2, scenario + " must remain editable");
        }
        foreach (string scenario in new[] { "right button", "outside x", "outside y", "mouse up", "repaint", "null event" }) {
            test = new SettingsSearchClickTests();
            Input(1); test.Gesture();
            Input(1.0625f, 2, scenario == "outside x" ? 100 : 10, scenario == "outside y" ? 32 : 10,
                scenario == "right button" ? 1 : 0,
                scenario == "mouse up" ? EventType.MouseUp : scenario == "repaint" ? EventType.Repaint : EventType.MouseDown);
            if (scenario == "null event") Event.current = null;
            var ignored = Event.current;
            var originalType = ignored == null ? EventType.Repaint : ignored.type;
            Require(!test.Gesture() && (ignored == null || ignored.type == originalType), scenario + " must be ignored without consumption");
            Input(1.125f, 2);
            Require(test.Gesture(), scenario + " must not overwrite the previous valid click");
        }
        test = new SettingsSearchClickTests();
        Input(1); test.Gesture();
        Input(1.25f, 2, 15);
        Require(test.Gesture() && Event.current.type == EventType.Used, "time and movement limits remain inclusive");
        Input(1.3125f, 2, 15);
        Require(!test.Gesture() && Event.current.type == EventType.MouseDown, "completed jump clears click history");
        test.ClearSearch();
        Require(test._searchQuery == string.Empty && test._searchWidget.ResetCalled && test._searchWidget.UnfocusCalled,
            "search clearing retains widget reset and unfocus");
        return "PASS: search click behavior, " + assertions + " assertions; production dispatch and gesture executed.";
    }
'@ + ($constants -join "`n") + "`n" + ($methods -join "`n") + "`n}")
[SettingsSearchClickTests]::Run()

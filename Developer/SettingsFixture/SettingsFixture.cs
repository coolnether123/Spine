using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace SpineSettingsFixture
{
    public static class SettingsFixture
    {
        private sealed class Target
        {
            internal Vector2 Point;
            internal int Frame;
        }

        private static readonly Dictionary<string, Target> targets = new Dictionary<string, Target>();
        private static readonly List<string> report = new List<string>();
        private static readonly Queue<Event> events = new Queue<Event>();
        private static Queue<string> plan;
        private static Harmony harmony;
        private static MethodInfo nativeQueue;
        private static bool waylith;
        private static float navigationAlpha;
        private static readonly Dictionary<string, Window> windows = new Dictionary<string, Window>();
        private static bool delivering, used;
        private static Vector2? menuPointer;
        private static FloatMenu fixtureMenu;
        private static int fixtureMouseControl;
        private static Func<Rect> visibleClip;
        private static Action<int> nativeGrab;
        private static Func<int, bool> nativeHas;
        private static Action nativeRelease;
        private static Event pending;
        private static EventType pendingPhase;
        private static Vector2 pendingScreen;
        private static Window pendingOwner;
        private static object drawer;
        private static string mode, destination;
        private static int frame, nextFrame, deadline;
        private static bool drawing, navigation;

        private static string FilePath(string extension) =>
            Path.Combine(GenFilePaths.ConfigFolderPath, "SpineSettingsFixture." + extension);

        [DebugAction("Spine settings fixture", "Run settings fixture")]
        public static void RunSettingsFixture()
        {
            if (plan != null) throw new InvalidOperationException("Fixture is already running");
            if (harmony == null) Install();
            report.Clear();
            events.Clear();
            fixtureMouseControl = 0;
            plan = new Queue<string>(File.ReadAllLines(FilePath("plan")).Where(line => line.Length > 0));
            nextFrame = Time.frameCount + 3;
            deadline = nextFrame + 100;
            if (File.Exists(FilePath("result"))) File.Delete(FilePath("result"));
        }

        private static void Install()
        {
            harmony = new Harmony("CoolNether123.Dev.SpineSettingsFixture");
            try
            {
                const string settings = "Spine.UI.SettingsFramework.";
                Patch(settings + "SettingsListDrawer", "Draw", "BeginDraw", "EndDraw");
                Patch(settings + "SettingsListDrawer", "DrawContextualHint", "Hint");
                Patch(settings + "SettingsListDrawer", "DrawViewToggle", "Toggle");
                Patch(settings + "SettingsListDrawer", "DrawFocusedSettingHighlight", "Row");
                Patch(settings + "SettingsListDrawer", "DrawPrimaryNavigation", "BeginNavigation", "EndNavigation");
                Patch(settings + "SettingsSearchWidget", "OnGUI", "Search");
                Patch("Spine.UI.ContextualSettings.ContextualSettingsService", "Bind", "Binding");
                Patch("Verse.FloatMenuOption", "DoGUI", "MenuOption");
                var label = AccessTools.Method(typeof(Widgets), "Label", new[] { typeof(Rect), typeof(string) });
                harmony.Patch(label, prefix: Hook("Label"));
                var adapter = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("RimWorldAgent.Runtime.WaylithImGuiInputAdapter")).FirstOrDefault(t => t != null);
                waylith = adapter != null;
                nativeQueue = waylith ? AccessTools.Method(adapter, "Queue") : null;
                if (waylith && nativeQueue == null) throw new MissingMethodException("IMGUI input queue");
                var updateMenu = AccessTools.Method(typeof(FloatMenu), "UpdateBaseColor");
                if (updateMenu != null) harmony.Patch(updateMenu, transpiler: Hook("ReadMenuPointer"));
                harmony.Patch(AccessTools.Method(typeof(FloatMenu), "SetInitialSizeAndPosition"),
                    prefix: Hook("MenuOpened"), transpiler: Hook("ReadMenuOrigin"));
                harmony.Patch(AccessTools.Method(typeof(FloatMenu), "PostClose"), postfix: Hook("MenuClosed"));
                if (!waylith)
                {
                    // Background Unity windows report Ignore even for an addressed mouse event.
                    // Let the engine's normal controls hit-test its raw phase and consume it.
                    var clip = AccessTools.TypeByName("UnityEngine.GUIClip");
                    visibleClip = (Func<Rect>)Delegate.CreateDelegate(typeof(Func<Rect>), AccessTools.PropertyGetter(clip, "visibleRect"));
                    nativeGrab = (Action<int>)Delegate.CreateDelegate(typeof(Action<int>), AccessTools.Method(typeof(GUI), "GrabMouseControl"));
                    nativeHas = (Func<int, bool>)Delegate.CreateDelegate(typeof(Func<int, bool>), AccessTools.Method(typeof(GUI), "HasMouseControl"));
                    nativeRelease = (Action)Delegate.CreateDelegate(typeof(Action), AccessTools.Method(typeof(GUI), "ReleaseMouseControl"));
                    var list = AccessTools.TypeByName(settings + "SettingsListDrawer");
                    var service = AccessTools.TypeByName("Spine.UI.ContextualSettings.ContextualSettingsService");
                    foreach (var method in new[] {
                        AccessTools.Method(typeof(GUI), "DoControl"),
                        AccessTools.Method(typeof(GUIUtility), "HitTest", new[] { typeof(Rect), typeof(Event) }),
                        AccessTools.Method(typeof(GUI), "HandleTextFieldEventForDesktop"),
                        AccessTools.Method(list, "TryHandleSearchResultDoubleClick"),
                        AccessTools.Method(service, "Bind")
                    }) harmony.Patch(method, transpiler: Hook("ReadWindowEventType"));
                    foreach (var end in AccessTools.GetDeclaredMethods(typeof(GUI)).Where(m => m.Name == "EndScrollView" && m.GetParameters().Length == 1))
                        harmony.Patch(end, transpiler: Hook("ReadWindowEventType"));
                    harmony.Patch(AccessTools.Method(typeof(Event), "Use"), prefix: Hook("RecordUse"));
                }
                var headers = AccessTools.TypeByName("Better_Work_Tab.UI.Headers.WorkTabHeaderRenderer");
                if (headers != null)
                    harmony.Patch(AccessTools.Method(headers, "DrawStandardHeaderColumn"), prefix: Hook("WorkHeader"));
                ObserveWindow(typeof(Dialog_ModSettings));
                ObserveWindow(typeof(FloatMenu));
                foreach (var window in typeof(Window).AllSubclassesNonAbstract())
                    if (window.Assembly.GetName().Name == "Better Work Tab" && typeof(MainTabWindow).IsAssignableFrom(window))
                        ObserveWindow(window);
                var partition = AccessTools.Method(AccessTools.TypeByName(settings + "SettingsListDrawer"), "PartitionPinnedEntries");
                harmony.Patch(partition, postfix: Hook("ListRect"));
                var root = AccessTools.Method(typeof(UIRoot_Play), "UIRootOnGUI");
                harmony.Patch(root, prefix: Hook("BeginPass"), finalizer: Hook("EndPass"));
            }
            catch
            {
                harmony.UnpatchAll(harmony.Id);
                harmony = null;
                throw;
            }
        }

        private static void MenuOpened(FloatMenu __instance)
        {
            if (plan != null && destination == "hint") fixtureMenu = __instance;
        }

        private static void MenuClosed(FloatMenu __instance)
        {
            if (__instance != fixtureMenu) return;
            fixtureMenu = null;
            menuPointer = null;
        }

        private static IEnumerable<CodeInstruction> ReadMenuOrigin(IEnumerable<CodeInstruction> instructions) =>
            Transpilers.MethodReplacer(instructions, AccessTools.PropertyGetter(typeof(UI), "MousePositionOnUIInverted"),
                AccessTools.Method(typeof(SettingsFixture), "MenuOrigin"));

        private static Vector2 MenuOrigin() => fixtureMenu != null && menuPointer.HasValue ?
            menuPointer.Value / Prefs.UIScale : UI.MousePositionOnUIInverted;

        private static IEnumerable<CodeInstruction> ReadMenuPointer(IEnumerable<CodeInstruction> instructions) =>
            Transpilers.MethodReplacer(instructions, AccessTools.PropertyGetter(typeof(Event), "mousePosition"),
                AccessTools.Method(typeof(SettingsFixture), "MenuMousePosition"));

        private static Vector2 MenuMousePosition(Event current) =>
            fixtureMenu != null && menuPointer.HasValue ? GUIUtility.ScreenToGUIPoint(menuPointer.Value) : current.mousePosition;

        private static IEnumerable<CodeInstruction> ReadWindowEventType(IEnumerable<CodeInstruction> instructions)
        {
            var body = Transpilers.MethodReplacer(instructions, AccessTools.PropertyGetter(typeof(Event), "type"),
                AccessTools.Method(typeof(SettingsFixture), "WindowEventType"));
            body = Transpilers.MethodReplacer(body, AccessTools.PropertyGetter(typeof(Event), "mousePosition"),
                AccessTools.Method(typeof(SettingsFixture), "WindowPointer"));
            foreach (var name in new[] { "GrabMouseControl", "HasMouseControl", "ReleaseMouseControl" })
                body = Transpilers.MethodReplacer(body, AccessTools.Method(typeof(GUI), name),
                    AccessTools.Method(typeof(SettingsFixture), name));
            return body;
        }

        // A background GUI.Window declines native capture. Keep the same control ID across
        // the posted down and up so GUI.DoControl can apply its normal hit test on release.
        private static void GrabMouseControl(int id)
        {
            if (delivering) { fixtureMouseControl = id; report.Add("CAPTURE " + id); }
            else nativeGrab(id);
        }

        private static bool HasMouseControl(int id) => delivering ? fixtureMouseControl == id :
            nativeHas(id);

        private static void ReleaseMouseControl()
        {
            if (delivering) fixtureMouseControl = 0;
            else nativeRelease();
        }

        private static EventType WindowEventType(Event input)
        {
            var type = input.type;
            if (delivering && !used && type == EventType.Ignore && input == Event.current)
            {
                // A scrolled-off control can still be laid out underneath the footer in
                // screen coordinates. Unity should ignore the click outside its clip.
                if ((pendingPhase == EventType.MouseDown || pendingPhase == EventType.MouseUp) &&
                    !visibleClip().Contains(WindowPointer(input))) return EventType.Ignore;
                return input.rawType;
            }
            return type;
        }

        private static Vector2 WindowPointer(Event input) => delivering && input == Event.current
            ? GUIUtility.ScreenToGUIPoint(pendingScreen) : input.mousePosition;

        private static void RecordUse(Event __instance)
        {
            if (delivering && __instance == Event.current)
            {
                used = true;
                if (report.Count < 300)
                    report.Add("USED " + new System.Diagnostics.StackTrace(2).GetFrame(0)?.GetMethod()?.Name);
            }
        }

        private static void ObserveWindow(Type type)
        {
            var draw = AccessTools.DeclaredMethod(type, "DoWindowContents");
            if (draw != null) harmony.Patch(draw, prefix: Hook("CaptureSurface"), finalizer: Hook("RestoreWindowEvent"));
        }

        private static void RestoreWindowEvent(Event __state)
        {
            if (__state != null) { Event.current = __state; delivering = false; }
        }

        private static void CaptureSurface(Window __instance, Rect __0, out Event __state)
        {
            __state = null;
            if (pending != null && __instance == pendingOwner)
            {
                __state = Event.current;
                var input = pending;
                pending = null;
                delivering = true;
                used = false;
                Event.current = input;
                Event.current.mousePosition = GUIUtility.ScreenToGUIPoint(pendingScreen);
                Event.current.type = pendingPhase;
                report.Add("WINDOW " + pendingPhase + " actual=" + Event.current.type + " raw=" + Event.current.rawType + " local=" + Event.current.mousePosition);
                return;
            }
            if (plan == null || delivering || Event.current.type != EventType.Repaint) return;
            string key = __instance is FloatMenu ? "menu" : __instance is Dialog_ModSettings ? "settings" : "work";
            windows[key] = __instance;
        }

        // Match the window from the prior repaint. Install input inside its normal draw
        // callback, after Unity has assigned that window its IMGUI control IDs.
        private static void PostWindowEvent(Event posted)
        {
            string key = destination.StartsWith("menu:", StringComparison.Ordinal) ? "menu" : destination == "workHeader" ? "work" : "settings";
            if (!windows.TryGetValue(key, out var window) || !Find.WindowStack.Windows.Contains(window))
                throw new InvalidOperationException("Visible window missing for " + destination);
            pendingPhase = posted.type;
            pendingScreen = posted.mousePosition;
            pendingOwner = window;
            pending = posted;
        }

        private static void WorkHeader(object __1, Rect __3)
        {
            if (plan == null || Event.current.type != EventType.Repaint) return;
            var column = Read(__1, "Column");
            var work = Str(Read(Read(column, "workType"), "defName"));
            if (work == "Art" || work == "Artistic" || Str(Read(column, "defName")) == "WorkPriority_Art")
                Mark("workHeader", __3.center);
        }

        private static void ListRect(Rect __result) => Mark("list", __result.center);

        private static void Inject(Event posted, out Event original)
        {
            original = Event.current;
            var phase = posted.type;
            posted.mousePosition = GUIUtility.ScreenToGUIPoint(posted.mousePosition);
            posted.type = phase;
            Event.current = posted;
            report.Add("DELIVER " + Event.current.type + " raw=" + Event.current.rawType + " local=" +
                Event.current.mousePosition + " char=" + (int)Event.current.character + " enabled=" + GUI.enabled);
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(SettingsFixture), name);
        private static void Patch(string type, string method, string prefix, string postfix = null)
        {
            var original = AccessTools.Method(AccessTools.TypeByName(type), method);
            if (original == null) throw new MissingMethodException(type, method);
            harmony.Patch(original, prefix: Hook(prefix), postfix: postfix == null ? null : Hook(postfix));
        }

        private static object Read(object value, string name)
        {
            if (value == null) return null;
            var type = value.GetType();
            return AccessTools.Field(type, name)?.GetValue(value) ?? AccessTools.Property(type, name)?.GetValue(value, null);
        }

        private static string Str(object value) => Convert.ToString(value, CultureInfo.InvariantCulture);
        private static void Mark(string key, Vector2 point)
        {
            if (plan == null || delivering || Event.current.type != EventType.Repaint) return;
            if (!targets.TryGetValue(key, out var target)) targets.Add(key, target = new Target());
            target.Point = GUIUtility.GUIToScreenPoint(point);
            target.Frame = Time.frameCount;
        }

        private static void BeginDraw(object __instance) { drawing = true; drawer = __instance; }
        private static void EndDraw(object __2) { mode = Str(__2); drawing = false; }
        private static void BeginNavigation() { navigation = true; }
        private static void EndNavigation() { navigation = false; }
        private static void Hint(Rect rect) => Mark("hint", new Vector2(rect.x + 12f, rect.center.y));
        private static void Toggle(Rect rect, object __1)
        {
            mode = Str(__1);
            Mark("simple", new Vector2(rect.x + rect.width * 0.25f, rect.center.y));
            Mark("advanced", new Vector2(rect.x + rect.width * 0.75f, rect.center.y));
        }
        private static void Search(Rect rect)
        {
            Mark("search", rect.center);
            Mark("clear", new Vector2(rect.xMax - 12f, rect.center.y));
        }
        private static void Row(Rect rowRect, object def, int depth) => Mark("row:" + Read(def, "Id"), rowRect.center);
        private static void Binding(Rect visibleRect, object target) => Mark("bind:" + Read(target, "SettingId"), visibleRect.center);
        private static void MenuOption(object __instance, Rect __0)
        {
            // The hint tooltip can cover the center of the menu it opened.
            Mark("menu:" + Read(__instance, "Label"), new Vector2(__0.x + 4f, __0.center.y));
        }
        private static void Label(Rect __0, string __1)
        {
            if (string.IsNullOrEmpty(__1)) return;
            if (drawing) Mark("label:" + __1, __0.center);
            if (navigation)
            {
                navigationAlpha = GUI.color.a;
                Mark("node:" + __1, __0.center);
                Mark("expand:" + __1, new Vector2(__0.x - 12f, __0.center.y));
            }
        }

        private static bool Visible(string key) =>
            targets.TryGetValue(key, out var target) && target.Frame >= Time.frameCount - 3;
        private static bool Window(string name) => Find.WindowStack.Windows.Any(w => w.GetType().Name == name);

        private static string Value(string key)
        {
            switch (key)
            {
                case "dim": return (navigationAlpha < 0.75f).ToString();
                case "hintText":
                    return targets.Keys.Where(k => k.StartsWith("label:Tip:") && Visible(k))
                        .OrderByDescending(k => targets[k].Frame).FirstOrDefault()?.Substring(6);
                case "window": return Window("Dialog_ModSettings").ToString();
                case "menu": return Find.WindowStack.Windows.Any(w => w is FloatMenu).ToString();
                case "windows": return string.Join(",", Find.WindowStack.Windows.Select(w => w.GetType().Name));
                case "mode": return mode;
                case "query": return Str(Read(drawer, "_searchQuery"));
                case "highlight": return Str(Read(drawer, "_highlightedSettingId"));
                case "pulse":
                    return (Time.realtimeSinceStartup - Convert.ToSingle(Read(drawer, "_highlightStartedAt")) < 2.5f).ToString();
                case "centered":
                    var target = "row:" + Value("highlight");
                    if (!Visible(target) || !Visible("list")) return "False";
                    float distance = targets[target].Point.y - targets["list"].Point.y;
                    report.Add("CENTER offset=" + distance);
                    return (Math.Abs(distance) <= 18f).ToString();
                case "tree": return Str(Read(drawer, "_showNavigation"));
                case "scrollY": return Str(((Vector2)Read(drawer, "_scrollPosition")).y);
                case "passiveNode": return Str(Read(Read(Read(drawer, "_navigation"), "PassiveFilter"), "Label"));
                case "node": return Str(Read(Read(Read(drawer, "_navigation"), "Filter"), "Label"));
                case "passive": return Str(Read(Read(Read(drawer, "_navigation"), "PassiveCategory"), "Label"));
                case "selection": return Find.WorldSelector.NumSelectedObjects.ToString();
                case "rows": return string.Join(",", ((IEnumerable)Read(drawer, "_scrollingSettings"))?.Cast<object>().Select(d => Str(Read(d, "Id"))).ToArray() ?? new string[0]);
                default: return Visible(key).ToString();
            }
        }

        private static void BeginPass(out Event __state)
        {
            __state = null;
            if (plan == null || Event.current.type != EventType.Repaint || Time.frameCount == frame) return;
            frame = Time.frameCount;
            if (pending != null) { pending = null; Finish("ERROR target window missed its input pass"); return; }
            if (frame < nextFrame) return;
            try
            {
                if (events.Count == 0 && !Prepare()) return;
                if (events.Count == 0) return;
                Event posted = events.Dequeue();
                if (!destination.StartsWith("bind:", StringComparison.Ordinal) && !waylith)
                    PostWindowEvent(posted);
                else if (waylith)
                    nativeQueue.Invoke(null, new object[] { posted });
                else
                    Inject(posted, out __state);
                if (events.Count == 0) nextFrame = frame + 3;
            }
            catch (Exception e) { Finish("ERROR " + e.GetBaseException()); }
        }
        private static void EndPass(Event __state)
        {
            if (__state != null) Event.current = __state;
        }

        private static bool Prepare()
        {
            if (plan.Count == 0) { Finish("DONE"); return false; }
            string line = plan.Peek();
            var parts = line.Split(new[] { ' ' }, 2);
            string verb = parts[0];
            string arg = parts.Length == 2 ? parts[1] : "";
            if (verb == "dismiss-welcome")
            {
                // Exercise the existing dismissal action in this disposable BWT profile.
                var tutorial = AccessTools.TypeByName("Better_Work_Tab.Features.Tutorial.BWTGeneralTutorial");
                AccessTools.Method(tutorial, "DismissWelcome").Invoke(null, null);
                report.Add("DISMISSED BWT welcome");
            }
            else if (verb == "store-probe")
            {
                // A separate marker tests replacement and restart without changing a player setting.
                var store = AccessTools.TypeByName("Spine.UI.SettingsFramework.SpineUiPreferenceStore");
                const string key = "CoolNether123.Dev.SpineSettingsFixture.Probe";
                if (arg == "write")
                {
                    var set = AccessTools.Method(store, "SetInt");
                    set.Invoke(null, new object[] { key, 1 });
                    set.Invoke(null, new object[] { key, 2 });
                }
                else if (arg != "read") throw new FormatException("Expected store-probe read or write");
                var actual = AccessTools.Method(store, "GetInt").Invoke(null, new object[] { key, -1 });
                report.Add((Equals(actual, 2) ? "PASS " : "FAIL ") + line + " actual=" + actual);
            }
            else if (verb == "assert" || verb == "read")
            {
                var assertion = arg.Split(new[] { '=' }, 2);
                string actual = Value(assertion[0]);
                bool pass = verb == "read" || assertion.Length == 2 && actual == assertion[1];
                report.Add((verb == "read" ? "OBSERVE " : pass ? "PASS " : "FAIL ") + line + " actual=" + actual);
            }
            else if (verb == "capture-pulse")
            {
                float age = Time.realtimeSinceStartup - Convert.ToSingle(Read(drawer, "_highlightStartedAt"));
                if (age < 0.7f) return false;
                if (age > 2f || string.IsNullOrEmpty(Value("highlight"))) throw new InvalidOperationException("Missed visible pulse");
                AccessTools.Method(AccessTools.TypeByName("RimWorldAgent.Runtime.AgentCaptureService"), "Capture")
                    .Invoke(null, new object[] { "arrival-mid-pulse" });
                report.Add("CAPTURE pulse age=" + age);
            }
            else if (verb == "pulse-duration")
            {
                float pulseStart = Convert.ToSingle(Read(drawer, "_highlightStartedAt"));
                float age = Time.realtimeSinceStartup - pulseStart;
                if (!string.IsNullOrEmpty(Value("highlight")) && age < 3f) return false;
                report.Add((age >= 2.4f && age <= 2.85f ? "PASS " : "FAIL ") + "pulse-duration seconds=" + age);
            }
            else if (verb == "snapshot")
            {
                report.Add("STATE " + string.Join(" ", new[] { "window", "menu", "windows", "mode", "tree", "query", "node", "passive", "highlight", "rows" }.Select(k => k + "=" + Value(k))));
                report.Add("TARGETS " + string.Join("|", targets.Keys.Where(Visible)));
            }
            else
            {
                destination = verb == "type" ? "search" : arg;
                if (!Visible(destination))
                {
                    if (frame < deadline) return false;
                    report.Add("FAIL missing target " + destination);
                }
                else
                {
                    Vector2 point = targets[destination].Point;
                    if (destination == "hint" || destination.StartsWith("menu:", StringComparison.Ordinal))
                        menuPointer = point;
                    else menuPointer = null;
                    report.Add("POST " + line + " screen=" + point);
                    if (verb == "type")
                        foreach (char character in arg)
                            events.Enqueue(new Event { character = character, mousePosition = point, type = EventType.KeyDown });
                    else if (verb == "scroll")
                        events.Enqueue(new Event { type = EventType.ScrollWheel, delta = new Vector2(0, 12), mousePosition = point });
                    else
                    {
                        if (!new[] { "click", "alt", "middle", "ctrlshift", "double" }.Contains(verb))
                            throw new FormatException("Unknown fixture verb " + verb);
                        var modifiers = verb == "alt" ? EventModifiers.Alt : verb == "ctrlshift" ? EventModifiers.Control | EventModifiers.Shift : EventModifiers.None;
                        int button = verb == "middle" ? 2 : 0;
                        if (!waylith && destination == "workHeader")
                            events.Enqueue(new Event { mousePosition = point, type = EventType.Repaint });
                        for (int count = 1; count <= (verb == "double" ? 2 : 1); count++)
                            foreach (EventType phase in new[] { EventType.MouseDown, EventType.MouseUp })
                                events.Enqueue(new Event { button = button, modifiers = modifiers, clickCount = count, mousePosition = point, type = phase });
                    }
                }
            }
            plan.Dequeue();
            deadline = frame + 100;
            return true;
        }
        private static void Finish(string status)
        {
            report.Add(status);
            File.WriteAllLines(FilePath("result"), report.ToArray());
            pending = null;
            pendingOwner = null;
            plan = null;
        }
    }
}

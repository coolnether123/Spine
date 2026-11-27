using System;
using System.Collections.Generic;
using System.Linq;
using Spine.Api;
using Spine.Caching;
using Spine.Harmony;
using Spine.UI.ContextualSettings;
using Spine.UI.SettingsFramework;
using static RimWorld.ModTestSupport.Test;

namespace Spine.Tests
{
    internal static class Program
    {
        private static int Main()
        {
            Start("Spine contracts");
            Run("cache bounds eviction reset and accounting", TestBoundedCache);
            Run("semantic version and capability comparison", TestVersionCapabilities);
            Run("patch operation identities", TestPatchOperationIdentities);
            Run("settings hint reserves space only when useful and is not a row", TestHint);
            Run("contextual gesture matching and stored-value fallback", TestGesture);
            Run("contextual Alt-left detection and rejection", TestContextualInput);
            Run("contextual hit rectangles use max-exclusive bounds", TestContextualHitRectBounds);
            Run("contextual overlap priority and duplicate binding", TestContextualOverlap);
            Run("MouseDown preserves the Repaint winner and can bind a new hit", TestContextualMouseDownFallback);
            Run("contextual multiple consumers release and cleanup", TestContextualLifecycle);
            Run("contextual deferred opening and exception isolation", TestContextualDeferredActions);
            Run("contextual exact group and root navigation", TestContextualNavigation);
            Run("contextual scroll and highlight presentation", TestContextualPresentation);
            Run("compact settings presentation thresholds", TestSettingsPresentationPolicy);
            Run("settings navigation preserves exact identity and unavailable fallback", TestSettingsNavigation);
            Run("transfer actions and contextual hints share a footer row", TestSettingsFooterRows);
            Run("settings document cache tracks visible rows and presentation inputs", TestSettingsDocumentCache);
            Run("pinned settings leave the pixel document and fit its viewport", TestSettingsPins);
            Run("tree document order is stable across section jumps", TestSettingsDocument);
            Run("every tree label is the title of its document heading", TestNavigationHeadings);
            Run("every heading can reach the viewport top at both UI scales", TestNavigationHeadingJumps);
            Run("enum buttons resolve localized or readable labels", TestEnumLabels);
            Run("nested sections keep rows owned by their closest heading", TestNestedSettingsSections);
            Run("search shows only matching sections and restores the document position", TestSettingsDocumentSearch);
            Run("scroll geometry shares snapped row edges and a fixed wheel step", TestSettingsScrollGeometry);
            Run("sidebar adapts to narrow windows and reveals the active row", TestSidebarReveal);
            Run("settings preparation is lazy and idempotent", TestSettingsPreparation);
            Run("legacy settings factories retain the 1.0 contract", TestLegacySettingDefinitions);
            Run("typed settings schema builds compatible definitions", TestSettingsSchema);
            Run("typed settings schema preserves definition metadata", TestSettingsSchemaMetadata);
            Run("contextual tooltips never add hints", TestContextualTooltipComposition);

            return Finish();
        }

        private static void TestSettingsFooterRows()
        {
            Equal(0, SettingsPresentationPolicy.FooterRows(false, false), "no footer is reserved without content");
            Equal(1, SettingsPresentationPolicy.FooterRows(true, false), "transfer actions use one row");
            Equal(1, SettingsPresentationPolicy.FooterRows(false, true), "the contextual hint uses one row");
            Equal(2, 1 + SettingsPresentationPolicy.FooterRows(true, true),
                "transfer actions, hint and the native close button occupy two rows");
        }

        private static void TestSettingsDocumentCache()
        {
            var setting = new SettingDefinition { Id = "first" };
            var rows = new List<SettingDefinition> { setting };
            var settings = new object();
            var filters = new SettingsFilterDefinition[0];
            var filter = new SettingsFilterDefinition();
            var cache = new SettingsDocumentCache();
            var document = new SettingsDocument(rows, filters, filters, (row, candidate) => int.MaxValue);
            bool Matches(string query = "", SettingsViewMode view = SettingsViewMode.Advanced,
                float width = 600f, float scale = 1f, SettingsFilterDefinition active = null) =>
                cache.Matches(rows, settings, filters, active, query, view, width, scale);
            cache.Store(document, rows, settings, filters, null, "", SettingsViewMode.Advanced, 600f, 1f);
            Require(Matches() && ReferenceEquals(document, cache.Document), "repeated frames reuse the document");
            Require(!Matches(query: "drag"), "typing invalidates");
            Require(!Matches(active: filter), "changing Filter invalidates");
            Require(!Matches(view: SettingsViewMode.Simple), "switching view invalidates");
            Require(!Matches(width: 601f), "changing width invalidates");
            Require(!Matches(scale: 0.8f), "changing scale invalidates");
            rows[0] = new SettingDefinition { Id = "second" };
            Require(!Matches(), "visible definition changes invalidate even when the count matches");
            rows[0] = setting;
            cache.Invalidate();
            Require(!Matches(), "a setting write invalidates predicate ownership");
        }

        private static void TestSettingsPins()
        {
            var top = new SettingDefinition { Id = "top", Pin = SettingPin.Top };
            var bottom = new SettingDefinition { Id = "bottom", Pin = SettingPin.Bottom };
            var first = new SettingDefinition { Id = "first" };
            var second = new SettingDefinition { Id = "second" };
            var visible = new List<SettingDefinition> { first, bottom, top, second };
            var pinnedTop = new List<SettingDefinition>();
            var pinnedBottom = new List<SettingDefinition>();
            var scrolling = new List<SettingDefinition>();
            SettingsPinLayout.Partition(visible, pinnedTop, pinnedBottom, scrolling);
            var filters = new SettingsFilterDefinition[0];
            var document = new SettingsDocument(scrolling, filters, filters, (row, filter) => int.MaxValue);
            Require(pinnedTop.SequenceEqual(new[] { top }), "the top band owns its setting");
            Require(pinnedBottom.SequenceEqual(new[] { bottom }), "the bottom band owns its setting");
            Require(document.Rows.SequenceEqual(new[] { first, second }), "the pixel document owns only scrolling settings");
            Require(SettingsPinLayout.Fits(24f, 24f, 6f, 120f), "small bands fit with their gaps");
            Require(!SettingsPinLayout.Fits(24f, 24f, 6f, 110f), "band gaps count toward the viewport limit");
        }

        private static void TestSettingsDocument()
        {
            var parent = new SettingsFilterDefinition { Id = "work", Category = SettingsPrimaryNavigation.Marker };
            var first = new SettingsFilterDefinition { Id = "drag", NavigationParentIds = new[] { parent.Id } };
            var second = new SettingsFilterDefinition { Id = "priority", NavigationParentIds = new[] { parent.Id, "" } };
            var rows = new[] { "priority", "misc", "drag", "drag.option" }
                .Select(id => new SettingDefinition { Id = id }).ToList();
            var document = new SettingsDocument(rows, new[] { parent }, new[] { parent, first, second },
                (row, filter) => row.Id.StartsWith(filter.Id, StringComparison.Ordinal) ? 0 : int.MaxValue);
            Require(document.Rows.Where(row => row.Id != null).Select(row => row.Id).SequenceEqual(new[] { "misc", "drag", "drag.option", "priority" }),
                "rows follow the tree, preserve group order, and appear once");
            Equal(1, document.Anchor(parent, null), "parent jumps to its heading");
            Equal(5, document.Anchor(parent, second), "child jumps to its own row");
            Equal(4, document.Rows.Count(row => row.Id != null), "jumps preserve every setting");
            Require(ReferenceEquals(first, document.SectionAt(4).Child), "scroll spy follows an interior row");
            Require(ReferenceEquals(second, document.SectionAt(5).Child), "scroll spy advances at next section");
        }

        private static void TestNavigationHeadings()
        {
            var parent = new SettingsFilterDefinition { Id = "work", Label = "Work tab", Category = SettingsPrimaryNavigation.Marker };
            var child = new SettingsFilterDefinition { Id = "drag", Label = "Reorder rows and columns", NavigationParentIds = new[] { parent.Id } };
            var standalone = new SettingsFilterDefinition { Id = "animation", Label = "Animations", NavigationParentIds = new[] { "" } };
            var toggle = new SettingDefinition { Id = child.Id, Label = "Drag and drop", Type = SettingType.Bool, EmphasizeAsHeader = true };
            var option = new SettingDefinition { Id = standalone.Id, Label = "Animate", Type = SettingType.Bool };
            var document = new SettingsDocument(new[] { toggle, option }, new[] { parent }, new[] { parent, child, standalone },
                (row, filter) => row.Id == filter.Id ? 0 : int.MaxValue);

            string[] expectedLabels = { "Animations", "All settings", "Work tab", "Reorder rows and columns" };
            Equal("Animations", document.Rows[0].Label, "a standalone section opens the document");
            Require(!document.Rows.Any(row => row.Label == "All settings"), "the root has no document heading");
            Equal(0, document.Anchor(null, null), "the root still jumps to the top");
            Equal(expectedLabels.Length, document.Sections.Count, "each visible tree node owns a heading");
            for (int i = 0; i < expectedLabels.Length; i++)
            {
                var section = document.Sections[i];
                Equal(expectedLabels[i], section.Label, "tree label and resolved heading share a title");
                if (!section.HasHeading) continue;
                var heading = document.Rows[document.Anchor(section.Category, section.Child)];
                Equal(section.Start, document.Anchor(section.Category, section.Child), "tree node targets its own section");
                Equal(SettingsHeadingStyle.Tree, SettingsDocument.HeadingStyle(true, section, 0), "tree root headings share a style");
                Equal(SettingsHeadingStyle.Tree, SettingsDocument.HeadingStyle(true, section, 3), "tree descendants share a style");
                Equal(SettingsHeadingStyle.Inline, SettingsDocument.HeadingStyle(true, null, 0), "unmapped headings stay muted");
                if (section.HasGeneratedHeading)
                    Equal(section.Label, heading.Label, "generated headings display the tree label verbatim");
                Require(heading.Type == SettingType.Header || ReferenceEquals(heading, toggle), "the first row really is a heading");
            }
            Equal(1, document.Rows.Count(row => row == toggle), "the existing heading toggle remains interactive and appears once");
            Equal(1, document.Rows.Count(row => row == option), "a heading above an ordinary setting preserves the setting");
        }

        private static void TestNavigationHeadingJumps()
        {
            foreach (float scale in new[] { 1f, 0.8f })
            {
                var geometry = new SettingsScrollGeometry(new[] { 43.3f, 39.4f, 60.1f, 41.2f, 30f }, scale);
                float viewportHeight = SettingsScrollGeometry.Snap(181.2f, scale);
                float lastHeading = geometry.HeadingTop(3, 10f);
                float contentHeight = geometry.ContentHeight(viewportHeight, lastHeading, 0f);
                Require(contentHeight > geometry.Height, "short final section receives bottom padding");
                foreach (int rowIndex in new[] { 0, 1, 3 })
                {
                    float headingTop = geometry.HeadingTop(rowIndex, 10f);
                    float scroll = SettingsScrollGeometry.Clamp(headingTop, contentHeight, viewportHeight, scale);
                    Require(Math.Abs((headingTop - scroll) * scale) <= 1f, "each heading reaches the viewport top within one screen pixel");
                    Equal(rowIndex, geometry.IndexAt(scroll), "scroll spy still selects the heading's own row");
                }
            }
        }

        private static void TestEnumLabels()
        {
            Equal("Every multiple of four", SettingsOptionLabels.Readable("EveryMultipleOfFour"), "PascalCase becomes sentence case");
            Equal("XML parser", SettingsOptionLabels.Readable("XMLParser"), "acronyms stay intact");
            Equal("Mouse button 2", SettingsOptionLabels.Readable("Mouse_Button2"), "word and digit boundaries are visible");
            Equal("Plain", SettingsOptionLabels.Readable("Plain"), "a single ordinary word already reads naturally");
        }

        private static void TestSettingsDocumentSearch()
        {
            var parent = new SettingsFilterDefinition { Id = "work", Label = "Work tab", Category = SettingsPrimaryNavigation.Marker };
            var child = new SettingsFilterDefinition { Id = "drag", Label = "Headers", NavigationParentIds = new[] { parent.Id } };
            var drag = new SettingDefinition { Id = "drag" };
            var misc = new SettingDefinition { Id = "misc" };
            var filtered = new SettingsDocument(new[] { drag }, new[] { parent }, new[] { child },
                (row, filter) => row.Id == filter.Id ? 0 : int.MaxValue, searching: true);
            Require(filtered.Sections.All(section => ReferenceEquals(section.Category, parent)),
                "the search tree contains only the matching branch");
            Equal(2, filtered.Rows.Count, "the breadcrumb and matched setting are the only document rows");
            Equal("Work tab › Headers", filtered.Rows[0].Label, "a breadcrumb replaces the empty parent heading");
            Equal(SettingsHeadingStyle.Inline, filtered.Sections.Single(section => section.Child == child).Style,
                "search results use a muted breadcrumb");
            var position = new SettingsSearchPosition();
            Equal(0f, position.Update(true, 96f), "search starts at the top");
            Equal(24f, position.Update(true, 24f), "scrolling search results preserves the saved offset");
            Equal(96f, position.Update(false, 24f), "clearing search returns to the original section");
            var full = new SettingsDocument(new[] { drag, misc }, new[] { parent }, new[] { child },
                (row, filter) => row.Id == filter.Id ? 0 : int.MaxValue);
            Equal(2, full.Rows.Count(row => row.Id != null), "cleared search restores every row");
        }

        private static void TestNestedSettingsSections()
        {
            var work = new SettingsFilterDefinition { Id = "work", Category = SettingsPrimaryNavigation.Marker };
            var priority = new SettingsFilterDefinition { Id = "priority", Category = SettingsPrimaryNavigation.Marker };
            var display = new SettingsFilterDefinition { Id = "display", NavigationParentIds = new[] { work.Id } };
            var range = new SettingsFilterDefinition { Id = "range", NavigationParentIds = new[] { priority.Id } };
            var displayHeading = new SettingDefinition { Id = "display", Type = SettingType.Header };
            var rangeHeading = new SettingDefinition { Id = "range", Type = SettingType.Header };
            var option = new SettingDefinition { Id = "priority.option" };
            var document = new SettingsDocument(new[] { displayHeading, rangeHeading, option },
                new[] { work, priority }, new[] { display, range }, (row, filter) =>
                {
                    if (filter == display) return row == displayHeading ? 0 : row == rangeHeading ? 1 : 2;
                    if (filter == range && row != displayHeading) return row == rangeHeading ? 0 : 1;
                    return int.MaxValue;
                });
            Equal(3, document.Anchor(priority, range), "nested priority section starts on its own heading");
            Equal(1, document.Sections.Single(section => section.Child == display).Rows.Count, "the broader section keeps only its own rows");
            Require(ReferenceEquals(range, document.SectionAt(4).Child), "priority options follow their own heading");
        }

        private static void TestSettingsScrollGeometry()
        {
            const float scale = 0.85f;
            var geometry = new SettingsScrollGeometry(new[] { 31.25f, 52.2f, 48f }, scale);
            foreach (float edge in geometry.Edges)
                Require(Math.Abs(edge * scale - Math.Round(edge * scale)) < 0.0001f, "row edge is a whole screen pixel");
            Equal(0, geometry.IndexAt(geometry.Edges[1] - 0.1f), "partially clipped row still owns the top");
            Equal(1, geometry.IndexAt(geometry.Edges[1]), "row edges are max-exclusive");
            float start = 0f;
            float remainder = 0f;
            float first = SettingsScrollGeometry.WheelEvent(start, 3f, scale, ref remainder);
            float next = SettingsScrollGeometry.WheelEvent(first, 3f, scale, ref remainder);
            Equal(0f, SettingsScrollGeometry.WheelEvent(first, -3f, scale, ref remainder),
                "reversing a Windows wheel notch returns to the original pixel");
            remainder = 0f;
            float fineScroll = start;
            for (int i = 0; i < 20; i++)
                fineScroll = SettingsScrollGeometry.WheelEvent(fineScroll, .025f, scale, ref remainder);
            Require(fineScroll > start && fineScroll < first, "fractional trackpad deltas accumulate");
            Require(Math.Abs((next - first) * scale - first * scale) < 0.0001f, "wheel distance is independent of row height");
        }

        private static void TestSidebarReveal()
        {
            Equal(0f, SettingsPrimaryNavigation.SidebarWidth(580f), "narrow windows use the section picker");
            Equal(248f, SettingsPrimaryNavigation.SidebarWidth(880f), "room for tree labels in wide settings");
            foreach (float scale in new[] { 1f, 0.8f })
                Equal(1f, SettingsPrimaryNavigation.RailDividerWidth(scale) * scale, "rail divider is one physical pixel");
            Equal(30f, SettingsPrimaryNavigation.RevealScroll(0f, 100f, 30f, 100f, 300f), "reveal just enough to include the row");
            Equal(30f, SettingsPrimaryNavigation.RevealScroll(30f, 50f, 30f, 100f, 300f), "visible row stays in place");
            Equal(10f, SettingsPrimaryNavigation.RevealScroll(80f, 10f, 30f, 100f, 300f), "reveal also follows upward transitions");
            Equal(200f, SettingsPrimaryNavigation.RevealScroll(0f, 280f, 30f, 100f, 300f), "reveal clamps at the end");
        }

        private static void TestHint()
        {
            Equal(0f, ContextualHintPolicy.ReservedHeight(null, 500, 32), "absent hint");
            Equal(26f, ContextualHintPolicy.ReservedHeight("x", 500, 32), "visible hint");
            Equal(0f, ContextualHintPolicy.ReservedHeight("x", 121, 32), "short list");
            Equal(26f, ContextualHintPolicy.ReservedHeight("x", 122, 32), "exact fit");
            Require(ContextualHintPolicy.IsInteractive("a {0} b"), "gesture menu");
            Require(!ContextualHintPolicy.IsInteractive("a b"), "static hint");
            Equal("Tip: Alt-click x {1}", ContextualHintPolicy.Format("Tip: {0} x {1}", "Alt-click"), "literal replacement");
            var hierarchy = new SettingsHierarchy(new[] { "a", "b", "c" }.Select(id =>
                new SettingDefinition { Id = id, Type = SettingType.Bool }).ToList());
            Equal(3, hierarchy.SettingCount, "only definitions count as rows");
            Require(!SettingsPresentationPolicy.ShowSearch(hierarchy.SettingCount), "compact list");
        }

        private static void TestGesture()
        {
            foreach (ContextualGesture gesture in Enum.GetValues(typeof(ContextualGesture)))
            for (int button = 0; button <= 2; button++)
            for (int modifiers = 0; modifiers < 8; modifiers++)
            {
                bool expected = gesture == ContextualGesture.MiddleClick ? button == 2 && modifiers == 0 :
                    button == 0 && (gesture == ContextualGesture.AltClick ? (modifiers & 1) != 0 : modifiers == 6);
                Equal(expected, ContextualGesturePolicy.Matches(gesture, button,
                    (modifiers & 1) != 0, (modifiers & 2) != 0, (modifiers & 4) != 0), "gesture matching");
            }
            Equal(ContextualGesture.AltClick, ContextualGesturePolicy.FromStored(-1), "negative preference");
            Equal(ContextualGesture.AltClick, ContextualGesturePolicy.FromStored(3), "unknown preference");
            Equal(ContextualGesture.CtrlShiftClick, ContextualGesturePolicy.FromStored(1), "stored shortcut");
            Equal("CoolNether123.Spine.ViewMode.a.b", SpineUiPreferenceKeys.ViewMode("a.b"), "consumer key");
            foreach (var mode in new[] { SettingsViewMode.Simple, SettingsViewMode.Advanced })
                Equal(mode, SpineUiPreferenceKeys.DecodeViewMode(SpineUiPreferenceKeys.EncodeViewMode(mode)), "mode round trip");
            Equal(SettingsViewMode.Simple, SpineUiPreferenceKeys.DecodeViewMode(7), "unknown mode");
        }

        private static void TestSettingsNavigation()
        {
            var state = new NavigationSettings();
            var root = new SettingDefinition { Id = "group", Type = SettingType.Bool,
                FieldName = nameof(NavigationSettings.Enabled), ControlsChildVisibility = true,
                ShowInSimpleView = true };
            var target = new SettingDefinition { Id = "ui.timePriorityCopyPasteButtons",
                Label = "Schedule copy paste buttons", ParentId = root.Id,
                ShowInSimpleView = false, ShowInAdvancedView = true };
            var hidden = new SettingDefinition { Id = "hidden", ShowInSimpleView = false,
                ShowInAdvancedView = false };
            var unavailableGroup = new SettingDefinition { Id = "unavailable", VisibleWhen = _ => false };
            var unavailableChild = new SettingDefinition { Id = "unavailable.child", ParentId = unavailableGroup.Id,
                ShowInSimpleView = true };
            var hierarchy = new SettingsHierarchy(new[] { root, target, hidden, unavailableGroup, unavailableChild });
            var result = hierarchy.Search("schedule copy paste", SettingsViewMode.All, state).Single();
            Require(ReferenceEquals(target, result), "search retains the registered definition identity");
            var plan = SettingsPrimaryNavigation.Resolve(new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, result.Id), hierarchy, state);
            Equal(target.Id, plan.TargetId, "exact search arrival");
            Require(!plan.UseSimpleView, "advanced target requests advanced view");
            Require(!state.Enabled, "navigation never enables the disabled ancestor");
            plan = SettingsPrimaryNavigation.Resolve(new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, hidden.Id, root.Id), hierarchy, state);
            Equal(root.Id, plan.TargetId, "hidden definition uses declared fallback");
            plan = SettingsPrimaryNavigation.Resolve(new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, unavailableChild.Id, root.Id), hierarchy, state);
            Equal(root.Id, plan.TargetId, "unavailable ancestor uses declared fallback");
            Require(SettingsPrimaryNavigation.Resolve(new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "missing"), hierarchy, state).IsRoot,
                "missing target returns to root");
            Require(!SettingsPrimaryNavigation.IsCategory(new SettingsFilterDefinition { Category = "systems" }),
                "ordinary consumer filters do not opt in");
            Require(SettingsPrimaryNavigation.IsCategory(new SettingsFilterDefinition { Category = "Spine.Settings.PrimaryNavigation" }),
                "explicit namespaced marker opts in");
            Equal(0f, SettingsPrimaryNavigation.SidebarWidth(580f), "narrow settings use compact navigation");
            float sidebarWidth = SettingsPrimaryNavigation.SidebarWidth(800f);
            Require(sidebarWidth > 0f && 800f - sidebarWidth - 8f >= 440f,
                "wide navigation preserves usable control width");
        }



        private sealed class NavigationSettings
        {
            public bool Enabled = false;
        }

        private static void TestBoundedCache()
        {
            var released = new List<string>();
            var cache = new BoundedLruCache<string, string>(
                10,
                release: (key, value) => released.Add(key));
            Require(cache.AddOrUpdate("a", "A", 4), "add a");
            Require(cache.AddOrUpdate("b", "B", 4), "add b");
            Require(
                cache.TryGet("a", out string value) && value == "A",
                "hit a");
            Require(!cache.TryGet("missing", out _), "miss missing");
            Require(cache.AddOrUpdate("c", "C", 4), "add c");
            Equal(2, cache.EntryCount, "entry count after eviction");
            Equal(8L, cache.UsedBytes, "bytes after eviction");
            Equal(1L, cache.Evictions, "eviction count");
            Require(released.Contains("b"), "least-recent b released");
            Require(!cache.AddOrUpdate("oversized", "X", 11), "oversized rejected");
            Equal(1L, cache.Hits, "hit counter");
            Equal(1L, cache.Misses, "miss counter");

            cache.Reset();
            Equal(0, cache.EntryCount, "reset count");
            Equal(0L, cache.UsedBytes, "reset bytes");
            Equal(0L, cache.Hits, "reset hits");
            Equal(0L, cache.Misses, "reset misses");
            Equal(0L, cache.Evictions, "reset evictions");
        }

        private static void TestVersionCapabilities()
        {
            SemanticVersion preview = SemanticVersion.Parse("1.2.3-alpha.1");
            SemanticVersion release = SemanticVersion.Parse("1.2.3");
            SemanticVersion next = SemanticVersion.Parse("1.3.0");
            Require(preview < release, "prerelease precedes release");
            Require(release < next, "minor comparison");
            SemanticVersion largePreview = SemanticVersion.Parse("1.2.3-9999999999999999999");
            SemanticVersion laterPreview = SemanticVersion.Parse("1.2.3-10000000000000000000");
            Require(largePreview < laterPreview, "numeric prerelease comparison does not overflow");
            Require(laterPreview > largePreview, "large prerelease ordering is symmetric");
            Require(laterPreview < preview, "large numeric prerelease precedes text identifiers");
            Require(!new SpineApiDescriptor("example", largePreview, SpineCapability.BoundedCaches)
                .Supports(laterPreview, SpineCapability.BoundedCaches),
                "capability negotiation rejects a newer numeric prerelease requirement");
            Equal(10, Enum.GetNames(typeof(SpineCapability)).Length, "capability inventory");
            Equal(0UL, (ulong)SpineCapability.None, "empty capability");
            Equal(1UL << 10, (ulong)SpineCapability.FluentTranspilers, "reserved capability");
            Equal(1UL << 2, (ulong)SpineCapability.BoundedCaches,
                "bounded-cache capability id is stable");
            Equal(1UL << 8, (ulong)SpineCapability.Settings,
                "settings capability id is stable");
            Equal(1UL << 9, (ulong)SpineCapability.HarmonyPatching,
                "Harmony capability id is stable");
            const SpineCapability retiredFluentTranspilers =
                (SpineCapability)(1UL << 10);
            Equal(1UL << 10, (ulong)retiredFluentTranspilers,
                "retired fluent-transpiler capability id remains reserved");
            Equal(1UL << 11, (ulong)SpineCapability.TooltipSizing,
                "tooltip capability id is stable");
            Equal(1UL << 12, (ulong)SpineCapability.ContextualSettings,
                "contextual-settings capability id is stable");
            Equal(1UL << 13, (ulong)SpineCapability.ModSettingsPages,
                "settings-page capability id is stable");
            Equal(1UL << 14, (ulong)SpineCapability.SettingsSchema,
                "settings-schema capability id is stable");
            Equal(1UL << 15, (ulong)SpineCapability.SettingsPreviewTransactions,
                "settings-preview transaction capability id is stable");

            var descriptor = new SpineApiDescriptor(
                "spine",
                release,
                SpineCapability.BoundedCaches);
            Require(
                descriptor.Supports(
                    new SemanticVersion(1, 2, 0),
                    SpineCapability.BoundedCaches),
                "supported handshake");
            Require(
                !descriptor.Supports(next, SpineCapability.BoundedCaches),
                "minimum version rejected");
            Require(
                !descriptor.Supports(release, SpineCapability.TooltipSizing),
                "missing capability rejected");

            var requirement = new SpineRequirement(
                "Spine.Tests",
                new SemanticVersion(1, 0, 0),
                SpineCapability.Settings |
                SpineCapability.TooltipSizing |
                SpineCapability.ContextualSettings |
                SpineCapability.ModSettingsPages |
                SpineCapability.SettingsSchema |
                SpineCapability.SettingsPreviewTransactions);
            var runtime = SpineRuntimeFacade.Instance;
            var supported = runtime.Check(requirement);
            Require(
                supported.IsCompatible,
                "runtime facade supports current requirement");
            Equal(
                "CoolNether123.Spine",
                runtime.Descriptor.ApiId,
                "runtime facade API id");
            Equal(
                new SemanticVersion(1, 2, 0),
                runtime.Descriptor.Version,
                "settings-page capability runtime version");
            Require(
                (runtime.Descriptor.Capabilities & retiredFluentTranspilers) ==
                SpineCapability.None,
                "runtime descriptor does not advertise the retired fluent-transpiler capability");
            var descriptorField = typeof(SpineRuntimeFacade).GetField(
                "CurrentDescriptor",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static);
            Require(
                descriptorField != null && descriptorField.IsInitOnly,
                "runtime descriptor is cached in a static readonly field");
            runtime.Require(requirement);

            const SpineCapability unknownCapability =
                (SpineCapability)(1UL << 63);
            var unavailable = runtime.Check(new SpineRequirement(
                "Future.Consumer",
                new SemanticVersion(1, 0, 0),
                unknownCapability));
            Require(
                !unavailable.IsCompatible,
                "runtime facade rejects missing capability");
            Equal(
                unknownCapability,
                unavailable.MissingCapabilities,
                "runtime facade reports exact missing capability");

            var tooNew = runtime.Check(new SpineRequirement(
                "Future.Consumer",
                new SemanticVersion(2, 0, 0),
                SpineCapability.None));
            Require(
                !tooNew.IsCompatible,
                "runtime facade rejects newer minimum");
        }

        private static void TestSettingsPreparation()
        {
            var settings = new CountingSettings();
            CountingSettings.ConstructorCalls = 0;
            var schema = new SettingsSchema<CountingSettings>();
            schema.Root.Toggle(
                "enabled",
                value => value.Enabled,
                "Enabled");
            schema.Root.Define("header", SettingType.Header, "Header");

            SettingsPreparation.Prepare(settings, schema.Definitions);
            Equal(1, CountingSettings.ConstructorCalls,
                "first unresolved default creates one pristine settings object");
            Equal(true, schema.Definitions[0].DefaultValue,
                "default is read from the pristine settings object");
            Equal(0, schema.Definitions[0].SortOrder, "first sort order prepared");
            Equal(1, schema.Definitions[1].SortOrder, "second sort order prepared");

            SettingsPreparation.Prepare(settings, schema.Definitions);
            Equal(1, CountingSettings.ConstructorCalls,
                "prepared definitions do not create another pristine object");
        }

#pragma warning disable CS0618
        private static void TestLegacySettingDefinitions()
        {
            Require(
                Attribute.IsDefined(typeof(SettingDefinitions), typeof(ObsoleteAttribute)),
                "legacy settings facade is marked obsolete");

            SettingDefinition toggle = SettingDefinitions.Toggle(
                "enabled",
                "Enabled",
                "Enabled",
                labelKey: "Enabled_Label",
                tooltip: "Enabled tooltip",
                tooltipKey: "Enabled_Tooltip",
                parentId: "general",
                simple: false,
                controlsChildren: true,
                scribeKey: "legacyEnabled");
            Equal(SettingType.Bool, toggle.Type, "legacy toggle type");
            Equal("Enabled", toggle.FieldName, "legacy toggle field");
            Equal("general", toggle.ParentId, "legacy toggle parent");
            Equal("legacyEnabled", toggle.ScribeKey, "legacy toggle scribe key");
            Require(!toggle.ShowInSimpleView, "legacy toggle simple-view flag");
            Require(toggle.ControlsChildVisibility, "legacy toggle child control");

            SettingDefinition slider = SettingDefinitions.Slider(
                "size", "Size", "Size", scribeKey: "legacySize");
            Equal(SettingType.Slider, slider.Type, "legacy slider type");
            Equal("legacySize", slider.ScribeKey, "legacy slider scribe key");

            SettingDefinition enumDefinition = SettingDefinitions.Enum(
                "mode", "Mode", typeof(SchemaMode), "Mode");
            Equal(typeof(SchemaMode), enumDefinition.EnumType, "legacy enum type");

            SettingDefinition colour = SettingDefinitions.Colour(
                "color", "Color", "Color", tooltipKey: "Color_Tooltip");
            Equal(SettingType.Color, colour.Type, "legacy colour type");
            Equal("Color_Tooltip", colour.TooltipKey, "legacy colour tooltip key");

            SettingDefinition header = SettingDefinitions.Header("general", "General");
            Equal(SettingType.Header, header.Type, "legacy header type");
            SettingDefinition button = SettingDefinitions.Button("reset", "Reset", _ => { });
            Equal(SettingType.Button, button.Type, "legacy button type");
            SettingDefinition custom = SettingDefinitions.Custom("custom", null);
            Equal(SettingType.Custom, custom.Type, "legacy custom type");
        }
#pragma warning restore CS0618

        private static void TestSettingsSchema()
        {
            var schema = new SettingsSchema<SchemaSettings>(
                SettingsSchemaConventions.LowerCamelCase,
                definition => definition.SearchKeywords = new[] { "schema" });
            SettingsScope<SchemaSettings> section = schema.Section(
                "group",
                "Group");
            SettingDefinition enabled = section.Toggle(
                    "enabled",
                    settings => settings.Enabled,
                    "Enabled",
                    "Tooltip",
                    onChanged: settings => settings.Changed++).
                DefaultTo(true).
                ControlsChildren().
                ScribeAs("legacyKey");
            SettingDefinition size = section.Slider(
                "size",
                settings => settings.Size,
                "Size",
                "Tooltip",
                onChanged: settings => settings.Changed++).
                Range(0f, 1f);
            SettingDefinition mode = section.Enum(
                "mode",
                settings => settings.Mode,
                "Mode",
                "Tooltip",
                labelProvider: value => value.ToString());
            SettingDefinition colour = section.Colour(
                "color",
                settings => settings.Color,
                "Color",
                "Tooltip")
                .Localized("ColorLabel", "ColorTooltip");

            Equal(5, schema.Definitions.Count,
                "section header and four rows retain insertion order");
            Equal("group", schema.Definitions[0].Id,
                "section creates a header row");
            Equal("group", enabled.ParentId,
                "section rows target the section header");
            Equal("legacyKey", enabled.ScribeKey,
                "explicit scribe refinement wins");
            Equal("size", size.ScribeKey,
                "lower-camel convention preserves an already lower-camel key");
            Equal("mode", mode.ScribeKey,
                "enum receives a convention key");
            Equal("color", colour.ScribeKey,
                "colour receives a convention key");
            Equal("schema", colour.SearchKeywords[0],
                "schema decorator applies to every added definition");
            Equal("ColorLabel", colour.LabelKey,
                "localized refinement sets the label key");
            Equal("ColorTooltip", colour.TooltipKey,
                "localized refinement sets the tooltip key");
            Require(enabled.ControlsChildVisibility, "children refinement enabled");
            Equal(true, enabled.DefaultValue, "default refinement applied");
            Equal("showPreview",
                SettingsSchemaConventions.LowerCamelCase("ShowPreview"),
                "lower-camel convention converts PascalCase fields");
            Equal("Mode", mode.EnumLabelProvider(SchemaMode.Mode),
                "typed enum label provider adapts to object callback");
            var changedSettings = new SchemaSettings();
            enabled.OnChanged(changedSettings);
            Equal(1, changedSettings.Changed,
                "typed change callback adapts to the runtime object callback");

            var underSchema = new SettingsSchema<SchemaSettings>();
            SettingDefinition under = underSchema.Under("parent").Toggle(
                "under",
                settings => settings.Enabled,
                "Under");
            Equal(1, underSchema.Definitions.Count,
                "Under adds no row of its own");
            Equal("parent", under.ParentId,
                "Under scopes subsequent rows under its parent");

            SettingDefinition nested = underSchema.Root.Under("nested-parent").Toggle(
                "nested",
                settings => settings.Enabled,
                "Nested");
            Equal("nested-parent", nested.ParentId,
                "root scopes can create nested scopes directly");

            SettingDefinition derived = underSchema.Root.DerivedEnum(
                "derived",
                settings => settings.Mode,
                (settings, value) => settings.Mode = value,
                "Derived mode",
                labelProvider: value => "Derived:" + value);
            SettingDefinition readOnly = underSchema.Root.ReadOnly(
                "summary",
                settings => settings.Mode.ToString(),
                "Summary");
            var derivedSettings = new SchemaSettings();
            derived.ValueSetter(derivedSettings, SchemaMode.Mode);
            Equal(SchemaMode.Mode, derived.ValueGetter(derivedSettings),
                "derived enum adapts typed getter and setter callbacks");
            Equal("Derived:Mode", derived.EnumLabelProvider(SchemaMode.Mode),
                "derived enum retains its typed label provider");
            Equal("Mode", readOnly.ReadOnlyValueProvider(derivedSettings),
                "read-only row adapts its typed value provider");

            bool resetCalled = false;
            nested.WithCustomReset(_ => true, _ => resetCalled = true);
            Require(nested.CustomHasNonDefaultValue(new SchemaSettings()),
                "custom reset refinement stores the non-default predicate");
            nested.CustomReset(new SchemaSettings());
            Require(resetCalled,
                "custom reset refinement stores the reset action");

            var nullConvention = new SettingsSchema<SchemaSettings>();
            SettingDefinition root = nullConvention.Root.Toggle(
                "root",
                settings => settings.Enabled,
                "Root");
            Equal<string>(null, root.ScribeKey,
                "null convention preserves null scribe-key behavior");

            RequireRejectsSelector(
                () => schema.Root.Toggle(
                    "property",
                    settings => settings.EnabledProperty,
                    "Property"),
                "property selector rejected");
            RequireRejectsSelector(
                () => schema.Root.Toggle(
                    "nested",
                    settings => settings.Nested.Enabled,
                    "Nested"),
                "nested selector rejected");
            RequireRejectsSelector(
                () => schema.Root.Toggle(
                    "method",
                    settings => settings.ReadEnabled(),
                    "Method"),
                "method selector rejected");
        }

        private static void TestSettingsSchemaMetadata()
        {
            Equal(6, (int)SettingType.Slider, "existing slider enum value retained");
            Equal(7, (int)SettingType.Int, "new integer enum value appended");
            Equal(8, (int)SettingType.Float, "new float enum value appended");
            Equal(9, (int)SettingType.Spacer, "new spacer enum value appended");
            Equal(10, (int)SettingType.DropdownListAdder,
                "new dropdown enum value appended");
            Equal(11, (int)SettingType.NumericInt,
                "new numeric-integer enum value appended");
            Equal(12, (int)SettingType.ReadOnly,
                "read-only enum value appended");

            var schema = new SettingsSchema<SchemaSettings>(
                SettingsSchemaConventions.LowerCamelCase);
            SettingDefinition integer = schema.Root.Int(
                "count",
                settings => settings.Count,
                "Count",
                "Count tooltip").
                DefaultTo(3).
                ValueRange(-2f, 8f).
                ValueLabels("Low", "High").
                FormattedAs("{0:0}");
            SettingDefinition floating = schema.Root.Float(
                "ratio",
                settings => settings.Ratio,
                "Ratio");
            SettingDefinition numeric = schema.Root.NumericInt(
                "numeric",
                settings => settings.Count,
                "Numeric");
            SettingDefinition button = schema.Root.Button(
                "button",
                "Apply",
                "Apply tooltip",
                settings => settings.Changed++);
            SettingDefinition dropdown = schema.Root.DropdownListAdder(
                "options",
                "Add option",
                () => new[] { "one", "two" },
                value => { });
            SettingDefinition custom = schema.Root.Custom(
                "custom",
                (rect, label, tooltip, settings, disabled) =>
                {
                    settings.Changed++;
                    return true;
                },
                "Custom",
                "Custom tooltip");
            SettingDefinition arbitrary = schema.Root.Field(
                "arbitrary",
                settings => settings.Selected,
                SettingType.Custom,
                "Arbitrary",
                configure: definition =>
                {
                    definition.SearchKeywords = new[] { "legacy", "alias" };
                    definition.Classification = SettingClassification.State;
                    definition.DisableAutoScribe = true;
                    definition.CustomHasNonDefaultValue = _ => true;
                    definition.CustomReset = _ => { };
                    definition.Suppressions = new List<SettingSuppression>
                    {
                        new SettingSuppression
                        {
                            When = _ => true,
                            Reason = _ => "Managed elsewhere"
                        }
                    };
                });
            var configuredSchema = new SettingsSchema<SchemaSettings>();
            configuredSchema.Section("header", "Header", null, definition =>
                {
                    definition.HeaderColor = new UnityEngine.Color();
                    definition.EmphasizeAsHeader = true;
                });
            SettingDefinition header = configuredSchema.Definitions[0];

            Equal(SettingType.Int, integer.Type, "typed integer definition type");
            Equal(nameof(SchemaSettings.Count), integer.FieldName,
                "typed integer field name");
            Equal("count", integer.ScribeKey, "typed integer scribe key convention");
            Equal(3, integer.DefaultValue, "integer default refinement");
            Equal(-2f, integer.MinValue, "integer lower bound");
            Equal(8f, integer.MaxValue, "integer upper bound");
            Equal("Low", integer.MinLabel, "numeric lower label");
            Equal("High", integer.MaxLabel, "numeric upper label");
            Equal("{0:0}", integer.ValueFormat, "numeric value format");
            Equal(SettingType.Float, floating.Type, "typed float definition type");
            Equal(SettingType.NumericInt, numeric.Type,
                "typed numeric integer definition type");
            var changedSettings = new SchemaSettings();
            button.OnChanged(changedSettings);
            Equal(1, changedSettings.Changed, "typed button callback adapts");
            Equal(SettingType.DropdownListAdder, dropdown.Type,
                "dropdown definition type");
            Equal("one", dropdown.DropdownOptionsProvider().First(),
                "dropdown options provider retained");
            Equal(SettingType.Custom, custom.Type, "custom definition type");
            Require(custom.CustomDrawer(
                    new UnityEngine.Rect(), "Custom", "Tooltip", changedSettings, false),
                "typed custom drawer adapts");
            Equal(2, changedSettings.Changed, "custom callback invoked");
            Equal(SettingClassification.State, arbitrary.Classification,
                "arbitrary definition preserves legacy classification");
            Require(arbitrary.DisableAutoScribe, "arbitrary scribe opt-out preserved");
            Equal("legacy", arbitrary.SearchKeywords[0],
                "arbitrary search metadata preserved");
            Require(arbitrary.GetActiveSuppression(changedSettings) != null,
                "suppression metadata is usable through the definition");
            Equal("header", header.Id, "configured section still adds a header");
            Require(header.EmphasizeAsHeader, "header configuration retained");

            SettingDefinition suppressed = schema.Root.Toggle(
                "suppressed",
                settings => settings.Enabled,
                "Suppressed").SuppressedWhen<SchemaSettings>(
                    settings => !settings.Enabled,
                    settings => "Managed elsewhere",
                    suppressorSettingId: "count",
                    linkLabel: "Count");
            var suppressedSettings = new SchemaSettings();
            suppressedSettings.Enabled = false;
            SettingSuppression activeSuppression =
                suppressed.GetActiveSuppression(suppressedSettings);
            Require(activeSuppression != null, "typed suppression activates");
            Equal("Managed elsewhere", activeSuppression.ResolveReason(suppressedSettings),
                "typed suppression reason adapts");
            Equal("count", activeSuppression.SuppressorSettingId,
                "suppression target retained");
            suppressedSettings.Enabled = true;
            Require(suppressed.GetActiveSuppression(suppressedSettings) == null,
                "typed suppression deactivates");

            var hierarchy = new SettingsHierarchy(new[]
            {
                header,
                schema.Root.Spacer("gap"),
                integer
            });
            Equal(1, hierarchy.SettingCount,
                "headers and spacers are excluded from configurable count");
            Require(hierarchy.GetFlattenedForView(SettingsViewMode.All, suppressedSettings)
                .Any(definition => definition.Type == SettingType.Spacer),
                "spacer remains in display traversal");
        }

        private static void RequireRejectsSelector(
            Action action,
            string description)
        {
            bool rejected = false;
            try
            {
                action();
            }
            catch (ArgumentException)
            {
                rejected = true;
            }

            Require(rejected, description);
        }

        private sealed class CountingSettings
        {
            internal static int ConstructorCalls;

            public CountingSettings()
            {
                ConstructorCalls++;
            }

            public bool Enabled = true;
        }

        private sealed class SchemaSettings
        {
            public bool Enabled;
            public float Size;
            public int Count;
            public float Ratio;
            public string Selected;
            public UnityEngine.Color Color;
            public SchemaMode Mode;
            public SchemaNested Nested = new SchemaNested();
            public int Changed;

            public bool EnabledProperty => Enabled;

            public bool ReadEnabled() => Enabled;
        }

        private sealed class SchemaNested
        {
            public bool Enabled;
        }

        private enum SchemaMode
        {
            Mode
        }

        private static void TestPatchOperationIdentities()
        {
            Equal(
                "method:first unresolved target",
                HarmonyPatchOperationKeys.ForMethod(
                    " first unresolved target "),
                "method identity trims its required stable name");
            Require(
                HarmonyPatchOperationKeys.ForMethod("first") !=
                HarmonyPatchOperationKeys.ForMethod("second"),
                "two unresolved targets retain distinct cache identities");

            bool rejected = false;
            try
            {
                HarmonyPatchOperationKeys.ForMethod(null);
            }
            catch (ArgumentException)
            {
                rejected = true;
            }

            Require(rejected, "an unnamed patch is rejected before caching");
        }

        private static void TestContextualInput()
        {
            var router = CreateContextRouter();
            Require(Routes(router, ContextualPointerEventType.MouseDown, 0, true),
                "Alt-left routes and therefore consumes");
            Require(!Routes(router, ContextualPointerEventType.MouseDown, 0, false),
                "ordinary left rejected");
            Require(!Routes(router, ContextualPointerEventType.MouseDown, 1, true),
                "right-click rejected");
            Require(!Routes(router, ContextualPointerEventType.MouseMove, 0, true),
                "Alt-hover rejected");
        }

        private static void TestContextualHitRectBounds()
        {
            var left = new ContextualHitRect(2f, 3f, 8f, 7f);
            var right = new ContextualHitRect(10f, 3f, 4f, 7f);

            Require(left.Contains(2f, 3f),
                "minimum corner accepted");
            Require(left.Contains(6f, 6f),
                "interior point accepted");
            Require(left.Contains(9.999f, 9.999f),
                "point immediately inside maximum edges accepted");
            Require(!left.Contains(10f, 6f),
                "maximum X edge rejected");
            Require(!left.Contains(6f, 10f),
                "maximum Y edge rejected");
            Require(!left.Contains(10f, 10f),
                "maximum corner rejected");
            Require(!left.Contains(10f, 6f) && right.Contains(10f, 6f),
                "adjacent rectangles do not both claim their shared boundary");
        }

        private static void TestContextualOverlap()
        {
            var router = new ContextualSettingsRouterCore();
            router.Acquire("consumer");
            var rect = new ContextualHitRect(0f, 0f, 30f, 30f);
            Require(router.Register("consumer", rect,
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Group, "group"), 100, 10),
                "group registered");
            Require(router.Register("consumer", rect,
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "exact"), -100, 10),
                "exact registered");
            Require(!router.Register("consumer", rect,
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "exact"), -100, 10),
                "duplicate rejected");
            Require(router.TryRoute(ContextClick(), 10, out ContextualBindingRecord winner),
                "overlap routed");
            Equal("exact", winner.Target.SettingId,
                "specificity outranks explicit priority");

            router.Register("consumer", rect,
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "late"), -100, 10);
            router.TryRoute(ContextClick(), 10, out winner);
            Equal("late", winner.Target.SettingId,
                "registration order deterministically breaks ties");
        }

        private static void TestContextualMouseDownFallback()
        {
            var router = new ContextualSettingsRouterCore();
            router.Acquire("consumer");
            var overlap = new ContextualHitRect(0f, 0f, 30f, 30f);
            var background = new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "background");
            var foreground = new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "foreground");
            router.Register("consumer", overlap, background, 10, 1);
            router.Register("consumer", overlap, foreground, 10, 1);

            var click = ContextClick();
            Require(router.TryRouteWithFallback(click, 2, "consumer", overlap, background, 10, out var winner),
                "first MouseDown bind should see the Repaint winner");
            Equal("foreground", winner.Target.SettingId, "early draw cannot displace the foreground");
            Require(router.TryRouteWithFallback(click, 2, "consumer", overlap, foreground, 10, out winner),
                "foreground MouseDown should find its existing binding");
            Equal("foreground", winner.Target.SettingId, "foreground wins in drawing order");

            var newRect = new ContextualHitRect(30f, 30f, 30f, 30f);
            var newClick = new ContextualPointerEvent(ContextualPointerEventType.MouseDown, 0, true, 40f, 40f);
            Require(router.TryRouteWithFallback(newClick, 2, "consumer", newRect, background, 10, out winner),
                "a newly pointed label can bind before Repaint");
            Equal("background", winner.Target.SettingId, "MouseDown registration is a fallback");
        }

        private static void TestContextualLifecycle()
        {
            var router = new ContextualSettingsRouterCore();
            var rect = new ContextualHitRect(0f, 0f, 30f, 30f);
            router.Acquire("a");
            router.Acquire("b");
            router.Register("a", rect,
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "a"), 0, 5);
            router.Register("b", rect,
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "b"), 1, 5);
            Equal(2, router.ConsumerCount, "two consumers acquired");
            router.Release("b");
            Equal(1, router.ConsumerCount, "one consumer remains");
            Require(router.TryRoute(ContextClick(), 5, out ContextualBindingRecord winner),
                "remaining consumer routes");
            Equal("a", winner.ConsumerId, "released consumer removed");
            router.Release("a");
            Equal(0, router.ConsumerCount, "final consumer released");
            Equal(0, router.RegistrationCount, "registrations cleaned");
            Require(!router.TryRoute(ContextClick(), 5, out _),
                "no routing or polling state without consumers");
        }

        private static void TestContextualDeferredActions()
        {
            var queue = new DeferredContextualActionQueue();
            int opened = 0;
            Require(queue.Enqueue(() => opened++), "open queued");
            Equal(0, opened, "opening is deferred");
            Require(!queue.Enqueue(() => opened += 10), "stacked open rejected");
            Require(queue.Drain(), "deferred open drained");
            Equal(1, opened, "one settings window requested");

            Exception isolated = null;
            queue.Enqueue(() => throw new InvalidOperationException("bad target"));
            Require(queue.Drain(exception => isolated = exception),
                "bad consumer action drained");
            Require(isolated is InvalidOperationException,
                "bad target exception isolated");
            Require(queue.Enqueue(() => opened++),
                "healthy consumer can queue after failure");
            queue.Drain();
            Equal(2, opened, "healthy navigation survives failure");
        }

        private static void TestContextualNavigation()
        {
            ContextualNavigationCandidate Lookup(string id)
            {
                switch (id)
                {
                    case "exact":
                        return new ContextualNavigationCandidate(id, true, true);
                    case "group":
                        return new ContextualNavigationCandidate(id, true, false);
                    case "hidden":
                        return new ContextualNavigationCandidate(id, false, true);
                    default:
                        return default(ContextualNavigationCandidate);
                }
            }

            ContextualNavigationPlan exact = ContextualNavigationResolver.Resolve(
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "exact", "group"),
                Lookup);
            Equal("exact", exact.TargetId, "exact target retained");
            Require(exact.UseSimpleView, "exact target chooses simple view");
            Require(!exact.IncludeChildren, "exact target remains narrow");

            ContextualNavigationPlan group = ContextualNavigationResolver.Resolve(
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Group, "group"),
                Lookup);
            Equal("group", group.TargetId, "group target retained");
            Require(!group.UseSimpleView, "advanced-only group chooses advanced view");
            Require(group.IncludeChildren, "group includes its section");

            ContextualNavigationPlan fallback = ContextualNavigationResolver.Resolve(
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "hidden", "group"),
                Lookup);
            Equal("group", fallback.TargetId, "hidden exact target falls back to group");
            Require(fallback.IncludeChildren, "fallback group includes its section");

            ContextualNavigationPlan root = ContextualNavigationResolver.Resolve(
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Root),
                Lookup);
            Require(root.IsRoot, "root target opens unfiltered settings");

            ContextualNavigationPlan missing = ContextualNavigationResolver.Resolve(
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "missing", "also-missing"),
                Lookup);
            Require(missing.IsRoot, "missing exact and group safely fall back to root");
        }

        private static void TestContextualPresentation()
        {
            Equal(75f,
                ContextualPresentationMath.CenteredScroll(100f, 100f, 50f, 300f),
                "target row centered");
            Equal(275f,
                ContextualPresentationMath.CenteredScroll(352f, 200f, 46f, 1000f),
                "section row centered with its top and bottom spacing");
            Equal(297f,
                ContextualPresentationMath.CenteredScroll(352f, 200f, 90f, 1000f),
                "wrapped section and suppression notice remain in the focused row height");
            Equal(0f,
                ContextualPresentationMath.CenteredScroll(10f, 100f, 30f, 300f),
                "scroll clamps at top");
            Equal(200f,
                ContextualPresentationMath.CenteredScroll(290f, 100f, 30f, 300f),
                "scroll clamps at bottom");
            Require(ContextualPresentationMath.IsHighlightActive(11.45f, 10f, 1.45f),
                "highlight remains active through its lifetime");
            Require(!ContextualPresentationMath.IsHighlightActive(11.46f, 10f, 1.45f),
                "highlight expires after its lifetime");
        }

        private static void TestSettingsPresentationPolicy()
        {
            Require(!SettingsPresentationPolicy.ShowSearch(4),
                "search must stay hidden below five settings");
            Require(SettingsPresentationPolicy.ShowSearch(5),
                "search must appear at five settings");
            Require(!SettingsPresentationPolicy.ShowViewModes(null), "an unconfigured drawer shows every setting");
            Require(!SettingsPresentationPolicy.ShowViewModes(new[] { new SettingsFilterDefinition { Id = "ordinary" } }),
                "ordinary filters do not opt a consumer into navigation");
            Require(!SettingsPresentationPolicy.ShowFilters(10) && SettingsPresentationPolicy.ShowFilters(11),
                "flat drawers retain the published filter threshold");
            Require(!SettingsPresentationPolicy.ShowViewModes(null, 10, 4) &&
                !SettingsPresentationPolicy.ShowViewModes(null, 11, 3) &&
                SettingsPresentationPolicy.ShowViewModes(null, 11, 4),
                "flat drawers retain the published Simple/Advanced threshold");
            Require(SettingsPresentationPolicy.ShowViewModes(new[] { new SettingsFilterDefinition {
                Id = "category", Category = SettingsPrimaryNavigation.Marker } }), "navigation metadata explicitly enables modes");
        }

        private static void TestContextualTooltipComposition()
        {
            Equal(
                "Faction relationship",
                ContextualTooltipComposition.FeatureOnly(
                    "Faction relationship  "),
                "feature tooltip changed");
            Equal<string>(
                null,
                ContextualTooltipComposition.FeatureOnly(null),
                "hint-only binding created a tooltip");
            Equal<string>(
                null,
                ContextualTooltipComposition.FeatureOnly("   "),
                "empty feature tooltip created a tooltip");
        }

        private static ContextualSettingsRouterCore CreateContextRouter()
        {
            var router = new ContextualSettingsRouterCore();
            router.Acquire("consumer");
            router.Register(
                "consumer",
                new ContextualHitRect(0f, 0f, 30f, 30f),
                new ContextualSettingsTarget(ContextualSettingsTargetLevel.Exact, "setting"),
                0,
                1);
            return router;
        }

        private static bool Routes(
            ContextualSettingsRouterCore router,
            ContextualPointerEventType type,
            int button,
            bool alt) =>
            router.TryRoute(
                new ContextualPointerEvent(type, button, alt, 10f, 10f),
                1,
                out _);

        private static ContextualPointerEvent ContextClick() =>
            new ContextualPointerEvent(
                ContextualPointerEventType.MouseDown,
                0,
                true,
                10f,
                10f);

    }
}

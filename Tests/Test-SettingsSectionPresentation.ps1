$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$drawer = Get-Content -Raw (Join-Path $root 'Source\Spine\UI\SettingsFramework\SettingsListDrawer.cs')
$widgets = Get-Content -Raw (Join-Path $root 'Source\Spine\UI\SettingsFramework\SettingWidgets.cs')

function Require-Source([string]$source, [string]$pattern, [string]$message) {
    if ($source -notmatch $pattern) { throw $message }
}

# These source contracts cover Unity draw calls that the pure executable cannot run.
Require-Source $drawer '(?s)DrawHeader\(headerRect, ref viewMode\);.*?_showNavigation = viewMode == SettingsViewMode.Advanced && categories.Count > 0;.*?PartitionPinnedEntries\(rect, visibleSettings,.*?GetNavigationDocument\(categories, settingsObject, viewMode, _searchQuery, _toolbarFilter, isSearching\).*?var rows = navigationRows \?\? _scrollingSettings;.*?new SettingsDocument\(rows, categories, Filters,' 'Apply view mode and real filters before building the table of contents.'
Require-Source $drawer '(?s)bool showSearchRail = _showNavigation && isSearching && _scrollingSettings.Count == 0;.*?if \(showSearchRail\).*?BuildVisibleSettings\(settingsObject, viewMode, useSearch: false\).*?DrawPrimaryNavigation\(fullRect, GetNavigationDocument\(.*?navigationRows: unfiltered\), clearSearch: true\);' 'Keep the section rail available when search matches only pinned rows or finds no rows.'
Require-Source $drawer '(?s)if \(jumped\).*?_jumpedDocument = document;.*?_scrollPosition.y != _jumpedScroll.*?ReferenceEquals\(_jumpedDocument, document\)\s*\? document.Anchor\(_jumpCategory, _jumpChild\)\s*: geometry.IndexAt\(_scrollPosition.y \+ listRect.height \* 0.2f\)' 'Keep the clicked section selected until the content scrolls again.'
Require-Source $drawer '(?s)if \(_revealCurrentSection && activeIndex >= 0\).*?_categoryScrollPosition.y = SettingsPrimaryNavigation.RevealScroll' 'Scroll spy reveals the active tree row using only the left scroll state.'
Require-Source $drawer '(?s)private List<SettingsFilterDefinition> PrimaryCategories\(\).*?SettingsPrimaryNavigation.IsCategory\(filter\).*?_primaryCategories.Add\(filter\)' 'Small and unmarked consumers must retain the simple list.'
Require-Source $drawer '(?s)for \(int index = 0; !_useLightSectionStyle && index < rows.Count; index\+\+\).*?SettingWidgets.DrawSectionPanel\(' 'Unmarked settings must retain their original section panels.'
Require-Source $drawer '(?s)if \(_useLightSectionStyle && StartsSectionPanel\(def\)\).*?rect.y \+= LightSectionTopSpace;.*?rect.height -= LightSectionTopSpace \+ LightSectionBottomSpace;' 'Light header spacing must be removed from the control rectangle.'
Require-Source $drawer '(?s)float sectionSpace = _useLightSectionStyle && StartsSectionPanel\(def\).*?LightSectionTopSpace \+ LightSectionBottomSpace.*?return controlHeight \+ sectionSpace \+\s*\(suppressionHeight \?\? MeasureSuppressionHeight' 'Scroll and focus measurement must include the same header spacing.'
Require-Source $drawer '(?s)SettingWidgets.DrawHeaderBool\(.*?disabled,\s*_useLightSectionStyle, headingStyle == SettingsHeadingStyle.Tree\)' 'Header toggles must receive the light style without losing their control.'
Require-Source $drawer '(?s)SettingWidgets.DrawHeader\(contentRect, label, sectionColor \?\? def.HeaderColor,\s*_useLightSectionStyle, headingStyle == SettingsHeadingStyle.Tree\)' 'Plain headers must receive the same opt-in style.'
Require-Source $widgets 'return DrawHeaderBool\(rect, label, ref value, headerColor, tooltip, disabled, false\);' 'Existing public toggle callers must retain the original style.'
Require-Source $widgets 'DrawHeader\(rect, label, color, false\);' 'Existing public header callers must retain the original style.'
Require-Source $widgets '(?s)private static void DrawSectionHeader\(.*?Text.Font = GameFont.Medium;' 'Section parents must use the medium heading font in both styles.'
Require-Source $widgets '(?s)GUI.color = treeHeading \? Color.white\s*: lightStyle \? Color.Lerp\(SettingLabelColor, accent, 0.5f\) : accent;' 'Tree headings are white and flat drawers retain their section accent.'
Require-Source $widgets '(?s)labelRect.width, lightStyle \? 1f : 2f\).*?lightStyle \? new Color\(accent.r, accent.g, accent.b, 0.35f\) : accent' 'Light parents must retain a visible one-pixel separator; compact headers must retain the two-pixel accent rule.'
Require-Source $drawer '(?s)GameFont labelFont = _useLightSectionStyle && StartsSectionPanel\(def\) && style != SettingsHeadingStyle.Inline\s*\? GameFont.Medium\s*: GameFont.Small;' 'Tree headings use the measured medium font and inline groups use small.'
Require-Source $widgets '(?s)private static void DrawSettingLabel\(.*?if \(!disabled\)\s*\{\s*GUI.color = SettingLabelColor;\s*\}\s*Widgets.Label\(rect, label\);' 'Ordinary child labels must retain their neutral color and unformatted text.'
Require-Source $widgets '(?s)DrawSectionHeader\(rect, labelRect, label, headerColor, lightStyle, treeHeading\);\s*Widgets.Checkbox\(.*?if \(!disabled && Widgets.ButtonInvisible\(labelRect\)\)' 'Header checkboxes and label clicks must remain functional.'
Require-Source $drawer '(?s)if \(active\).*?Widgets.DrawHighlight\(row\);.*?else if \(PointerOverVisibleControl\(pointerInRail, row\)\) Widgets.DrawLightHighlight\(row\);' 'Highlight the active section and keep the hover fill.'
Require-Source $drawer 'private SettingsFilterDefinition _activeFilter;' 'Existing search adapters must retain their active-filter field boundary.'
Require-Source $drawer '(?s)void SelectCategory\(.*?\{\s*_jumpCategory = category;\s*_jumpChild = child;\s*_sectionJumpPending = true;' 'Selection queues a jump to a document anchor.'
Require-Source $drawer '(?s)if \(navigationWidth == 0f\).*?Widgets.ButtonText\(' 'Constrained widths must retain the section picker.'
Require-Source $drawer 'BeginPixelScroll\(navigationRect, ref _categoryScrollPosition' 'Category scrolling must retain its own state.'
Require-Source $drawer 'BeginPixelScroll\(listRect, ref _scrollPosition' 'Content scrolling must retain its own state.'
$disclosure = [regex]::Match($drawer, '(?s)private void DrawNavigationDisclosure\(.*?(?=private sealed class NavigationRow)').Value
if (!$disclosure -or $disclosure -match 'GUI\.matrix|RotateAroundPivot') {
    throw 'Tree disclosure drawing must preserve the clipped pane transform at fractional scales.'
}
Require-Source $drawer '(?s)DrawFocusedSettingHighlight\(rowRect, def, depths\[i\]\);.*?DrawSettingRow\(' 'Contextual focus must still render before controls.'
Require-Source $drawer 'Widgets.DrawBox\(highlightRect, 2\);' 'The functional contextual-focus outline must remain.'
Require-Source $drawer '(?s)float top = pixelScroll \? geometry.Edges\[focus\].*?float height = pixelScroll \? geometry.RowHeight\(focus\).*?ContextualPresentationMath.CenteredScroll\(top, listRect.height, height, viewHeight\)' 'Contextual centering uses the same measured row geometry as section jumps.'

# Hierarchy geometry on opted-in pages: one label origin, one control column, depth-aware headings.
Require-Source $drawer '(?s)float gutter = LeftGutter\(\);\s*float indent = gutter \+ depth \* IndentPerLevel;' 'Every row must share the reset gutter so indentation alone expresses depth.'
Require-Source $drawer '(?s)if \(_useLightSectionStyle\)\s*\{\s*//[^\n]*\s*resetRect = new Rect\(\s*contentRect.x - ResetButtonSize - ResetGutterGap,' 'Opted-in reset icons must sit in the gutter at every depth, never shifting a parent right of its children.'
Require-Source $drawer 'return _useLightSectionStyle && ShowResetIcons \? ResetButtonSize \+ ResetGutterGap : 0f;' 'Compact consumers must keep their original reset geometry.'
Require-Source $drawer '(?s)SettingWidgets.BeginControlColumn\(ControlColumnLeft\(controlRow.x, controlRow.width\)\);.*?finally\s*\{\s*if \(_useLightSectionStyle\)\s*\{\s*SettingWidgets.EndControlColumn\(\);' 'The fixed control column must be scoped to one row and always released.'
Require-Source $drawer 'return rowX \+ gutter \+ Mathf.Max\(0f, rowWidth - gutter\) \* ControlColumnFraction;' 'The control column must be measured from the unindented row.'
Require-Source $drawer '(?s)bool subsection = _useLightSectionStyle &&\s*\(headingStyle \?\? SettingsDocument.HeadingStyle\(false, null, depth\)\) == SettingsHeadingStyle.Inline;' 'Inline style follows tree membership with depth as the flat-drawer fallback.'
Require-Source $drawer '(?s)&& subsection\s*\?\s*SettingWidgets.DrawSubsectionHeaderBool\(' 'Nested header toggles must use the subsection style.'
Require-Source $drawer '(?s)if \(subsection\)\s*\{\s*SettingWidgets.DrawSubsectionHeader\(contentRect, label, sectionColor \?\? def.HeaderColor\);' 'Nested plain headers must use the subsection style.'
Require-Source $drawer 'string label = _toolbarFilter != null \? _toolbarFilter.Label : FilterLabel;' 'The Filter button must show only its own filter, never the tree selection.'
Require-Source $drawer 'Rect simpleRect = new Rect\(rect.x, rect.y, segmentWidth, rect.height\);' 'The view toggle must use the full toolbar height.'
if ($drawer -match 'rect.LeftHalf\(\).ContractedBy\(2f\)') { throw 'The view toggle must not shrink below the toolbar baseline.' }

Require-Source $drawer '\.NavigationLabel \?\? Section\.Label' 'The tree uses the document heading label.'
Require-Source $drawer 'heading\?\.HeadingLabel \?\? GetSettingLabel\(def\)' 'The right pane renders document headings and the search breadcrumb.'
Require-Source $drawer '(?s)geometry\.ContentHeight\(listRect.height,.*?geometry\.HeadingTop\(anchor,' 'The jump and bottom padding must use the rendered heading position.'
Require-Source $widgets '(?s)currentLabel = ResolveEnumLabel\(.*?optionLabel = ResolveEnumLabel\(.*?SettingsOptionLabels\.Readable' 'The selected value and each menu option use the localized display path.'

Require-Source $drawer 'if \(Overflows\)\s*\{\s*Width = ScrollContentWidth\(viewport.width, true\);' 'Reserve the scrollbar gutter in the tree row and its selection highlight.'
Require-Source $drawer '_measuredListWidth = ScrollContentWidth\(rect.width, pixelScroll\);' 'Reserve the scrollbar gutter before measuring either settings layout.'
Require-Source $drawer '(?s)Rect viewRect = new Rect\(0f, 0f, _measuredListWidth, viewHeight\);.*?Widgets.BeginScrollView\(listRect, ref _scrollPosition, viewRect\);.*?Rect rowRect = new Rect\(0f, top \+ topPadding, viewRect.width, height - topPadding\);' 'Flat and tree settings rows use the measured width and keep their bottom edge after top padding.'
Require-Source $drawer 'if \(reserveScrollbar\) viewport.width = ScrollContentWidth\(viewport.width, true\);' 'Keep the tree and content clip clear of the scrollbar gutter.'

$scrollbarDimensions = [regex]::Matches($drawer, '(?m)^        private const float Scrollbar(?:Width|Gutter) = [^;]+;').Value -join "`n"
$contentWidth = [regex]::Match($drawer, '(?ms)^        private static float ScrollContentWidth\(.*?^        \}').Value
$snap = [regex]::Match((Get-Content -Raw (Join-Path $root 'Source/Spine/UI/SettingsFramework/SettingsFilterDefinition.cs')), '(?m)^        internal static float Snap\([^\n]+\n[^;]+;').Value
Add-Type -TypeDefinition (@'
using System;
public static class SettingsScrollbarGutterContract {
    private static class Prefs { internal static float UIScale; }
    private static class Mathf { internal static float Max(float a, float b) => Math.Max(a, b); }
    private static class SettingsScrollGeometry {
'@ + $snap + "`n}`n" + $scrollbarDimensions + "`n" + $contentWidth + @'

    public static int Run() {
        int assertions = 0;
        foreach (bool pixelScroll in new[] { false, true }) {
            foreach (float scale in new[] { 1f, .8f }) {
                Prefs.UIScale = scale;
                float expectedPixels = scale == 1f ? 12f : 10f;
                float scrollbar = pixelScroll ? SettingsScrollGeometry.Snap(16f, scale) : 16f;
                float width = ScrollContentWidth(400f, pixelScroll);
                float gutterPixels = (400f - scrollbar - width) * scale;
                if (Math.Abs(gutterPixels - expectedPixels) > .001f)
                    throw new Exception("Incorrect right gutter at scale " + scale + ": " + gutterPixels);
                assertions++;
                if (ScrollContentWidth(1f, pixelScroll) != 1f)
                    throw new Exception("Keep a positive width in a constrained pane.");
                assertions++;
            }
        }
        return assertions;
    }
}
'@)
Write-Output "PASS: scrollbar gutter in tree and flat layouts, $([SettingsScrollbarGutterContract]::Run()) assertions."

Write-Output 'PASS: opted-in pages share light sections in both modes with one label origin, one control column, depth-aware headings, and an independent Filter; compact consumers, child labels, controls, focus, and both scroll owners remain intact.'

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$drawer = Get-Content -Raw (Join-Path $root 'Source\Spine\UI\SettingsFramework\SettingsListDrawer.cs')
$widgets = Get-Content -Raw (Join-Path $root 'Source\Spine\UI\SettingsFramework\SettingWidgets.cs')

function Require-Source([string]$source, [string]$pattern, [string]$message) {
    if ($source -notmatch $pattern) { throw $message }
}

# These source contracts cover Unity draw calls that the pure executable cannot run.
Require-Source $drawer '(?s)DrawHeader\(headerRect, ref viewMode\);.*?List<SettingsFilterDefinition> categories = PrimaryCategories\(\);\s*_navigation.Filter = _activeFilter;\s*_useLightSectionStyle = _navigation.ApplyPresentation\(viewMode, categories.Count > 0, Filters\);\s*_activeFilter = _navigation.Filter;\s*if \(!LegacyBcl.IsNullOrWhiteSpace\(_searchQuery\)\) _navigation.ClearScrollSpy\(\);\s*if \(_useLightSectionStyle\)\s*\{\s*listRect = DrawPrimaryNavigation' 'The final view mode must gate navigation and light sections together and clear stale scope before list drawing.'
Require-Source $drawer '(?s)CenterOnSettingId\(.*?Widgets.BeginScrollView\(listRect, ref _scrollPosition, viewRect\);.*?float rowHeight = MeasureRowHeight\(def, settingsObject\);\s*if \(SettingsPrimaryNavigation.CrossesViewportTop\(curY, rowHeight, _scrollPosition.y\)\)\s*topVisibleSetting = def;' 'Scroll observation must use the actual measured scrolling rows after contextual centering and right-pane input.'
Require-Source $drawer '(?s)Widgets.EndScrollView\(\);\s*_navigation.ObserveScroll\(topVisibleSetting \?\? _scrollingSettings.LastOrDefault\(\),\s*_hierarchy, Filters, settingsObject, isSearching\);' 'Scroll observation must be passive and retain a safe final-row fallback.'
Require-Source $drawer '(?s)if \(revealTop >= 0f && !Mouse.IsOver\(navigationRect\)\)\s*_categoryScrollPosition.y = SettingsPrimaryNavigation.RevealScroll\(' 'Passive reveal must affect only left scroll and yield to direct left-pane interaction.'
Require-Source $drawer '(?s)private List<SettingsFilterDefinition> PrimaryCategories\(\).*?SettingsPresentationPolicy.ShowFilters\(_hierarchy.SettingCount\).*?Filters.Where\(SettingsPrimaryNavigation.IsCategory\)' 'Small and unmarked consumers must retain the simple list.'
Require-Source $drawer '(?s)for \(int index = 0; !_useLightSectionStyle && index < _scrollingSettings.Count; index\+\+\).*?SettingWidgets.DrawSectionPanel\(' 'Simple and unmarked settings must retain their original section panels.'
Require-Source $drawer '(?s)if \(_useLightSectionStyle && StartsSectionPanel\(def\)\).*?rect.y \+= LightSectionTopSpace;.*?rect.height -= LightSectionTopSpace \+ LightSectionBottomSpace;' 'Light header spacing must be removed from the control rectangle.'
Require-Source $drawer '(?s)float sectionSpace = _useLightSectionStyle && StartsSectionPanel\(def\).*?LightSectionTopSpace \+ LightSectionBottomSpace.*?return controlHeight \+ sectionSpace \+ MeasureSuppressionHeight' 'Scroll and focus measurement must include the same header spacing.'
Require-Source $drawer '(?s)SettingWidgets.DrawHeaderBool\(.*?disabled,\s*_useLightSectionStyle\)' 'Header toggles must receive the light style without losing their control.'
Require-Source $drawer 'SettingWidgets.DrawHeader\(contentRect, label, sectionColor \?\? def.HeaderColor, _useLightSectionStyle\)' 'Plain headers must receive the same opt-in style.'
Require-Source $widgets 'return DrawHeaderBool\(rect, label, ref value, headerColor, tooltip, disabled, false\);' 'Existing public toggle callers must retain the original style.'
Require-Source $widgets 'DrawHeader\(rect, label, color, false\);' 'Existing public header callers must retain the original style.'
Require-Source $widgets '(?s)private static void DrawSectionHeader\(.*?Text.Font = GameFont.Medium;' 'Section parents must use the medium heading font in both styles.'
Require-Source $widgets 'GUI.color = lightStyle \? Color.Lerp\(SettingLabelColor, accent, 0.5f\) : accent;' 'Light parents must carry a distinct restrained accent; compact headers must retain the full accent.'
Require-Source $widgets '(?s)labelRect.width, lightStyle \? 1f : 2f\).*?lightStyle \? new Color\(accent.r, accent.g, accent.b, 0.35f\) : accent' 'Light parents must retain a visible one-pixel separator; compact headers must retain the two-pixel accent rule.'
Require-Source $drawer '(?s)GameFont labelFont = _useLightSectionStyle && StartsSectionPanel\(def\)\s*\? GameFont.Medium\s*: GameFont.Small;\s*float controlHeight = Mathf.Max\(RowHeight, MeasureText\(GetSettingLabel\(def\), labelWidth, labelFont\) \+ 8f\);' 'Light parent measurement must use its heading font; children and compact consumers must retain small-font measurement.'
Require-Source $widgets '(?s)private static void DrawSettingLabel\(.*?if \(!disabled\)\s*\{\s*GUI.color = SettingLabelColor;\s*\}\s*Widgets.Label\(rect, label\);' 'Ordinary child labels must retain their neutral color and unformatted text.'
Require-Source $widgets '(?s)DrawSectionHeader\(rect, labelRect, label, headerColor, lightStyle\);\s*Widgets.Checkbox\(.*?if \(!disabled && Widgets.ButtonInvisible\(labelRect\)\)' 'Header checkboxes and label clicks must remain functional.'
Require-Source $drawer '(?s)bool active = _navigation.IsSelected\(entry.Category, entry.Child\);\s*if \(active\) Widgets.DrawHighlight\(row\);\s*else if \(Mouse.IsOver\(row\)\) Widgets.DrawLightHighlight\(row\);' 'Navigation must retain parent and child selection and add a restrained hover fill.'
Require-Source $drawer 'private SettingsFilterDefinition _activeFilter;' 'Existing search adapters must retain their active-filter field boundary.'
Require-Source $drawer '(?s)_navigation.Select\(category, child\);\s*_activeFilter = child;' 'Subsection selection must update the existing search-filter observation boundary.'
Require-Source $drawer '(?s)_navigation.Reveal\(.*?\);\s*_activeFilter = _navigation.Filter;' 'Contextual arrival must update the existing search-filter observation boundary.'
Require-Source $drawer '(?s)if \(navigationWidth == 0f\).*?Widgets.ButtonText\(' 'Constrained widths must retain the category picker.'
Require-Source $drawer 'Widgets.BeginScrollView\(navigationRect, ref _categoryScrollPosition' 'Category scrolling must retain its own state.'
Require-Source $drawer 'Widgets.BeginScrollView\(listRect, ref _scrollPosition' 'Content scrolling must retain its own state.'
if ([regex]::Matches($drawer, 'Widgets.BeginScrollView\(').Count -ne 2) {
    throw 'Settings must have exactly the category and content scroll owners.'
}
Require-Source $drawer '(?s)DrawFocusedSettingHighlight\(rowRect, def, visualDepth\);.*?DrawSettingRow\(' 'Contextual focus must still render before controls.'
Require-Source $drawer 'Widgets.DrawBox\(highlightRect, 2\);' 'The functional contextual-focus outline must remain.'
Require-Source $drawer '(?s)private void ScrollToIndex\(.*?float focusedRowHeight = RowHeight;.*?if \(i == index && _useLightSectionStyle\)\s*\{\s*focusedRowHeight = rowHeight;\s*\}.*?ContextualPresentationMath.CenteredScroll\(\s*targetY,\s*listHeight,\s*focusedRowHeight,\s*viewHeight\)' 'Contextual centering must use the measured target height on opted-in pages and retain the legacy default otherwise.'

Write-Output 'PASS: opted-in parents use medium text, restrained accents, thin rules, and matching measurement; simple consumers, child labels, controls, focus, and both scroll owners remain intact.'

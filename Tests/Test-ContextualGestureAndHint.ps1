#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
function ReadSource($name) { Get-Content -Raw (Join-Path $root "Source/Spine/UI/$name.cs") }
function Require($ok, $message) { if (!$ok) { throw $message } }
$d = ReadSource 'SettingsFramework/SettingsListDrawer'
$f = ReadSource 'SettingsFramework/ModSettingsFacade'
$s = ReadSource 'ContextualSettings/ContextualSettingsService'
$widgets = ReadSource 'SettingsFramework/SettingWidgets'
Require ($s -match '(?s)private bool Bind\(.*?ContextualGesturePolicy\.Matches\(.*?new ContextualPointerEvent\(\s*ContextualPointerEventType.MouseDown,\s*0,\s*true,\s*screenMouse.x,\s*screenMouse.y\)' -and $s -notmatch '!evt.alt') 'Contextual click routing changed'
Require ($s -match 'Intersect\(.*?SettingsClip.Value\)') 'Settings bindings must be clipped to the visible pane'
Require ($d -match '(?s)RequireContextualBinding \|\| HasContextualBinding') 'Consumer hints need at least one binding'
$allFiles = Get-ChildItem "$root/Source" -File -Recurse -Filter *.cs
Require (@($allFiles | Select-String -AllMatches -Pattern 'CoolNether123\.Spine\.ContextualGesture' | ForEach-Object Matches).Count -eq 1) 'Gesture key must have a single owner'
Require ($d.Contains('public string ContextualHintLabel { get; set; }')) 'Missing drawer hint'
Require ([regex]::Matches($d,'(?m)^\s+DrawContextualHint\(').Count -eq 1) 'Expected one hint draw'
$draw = [regex]::Match($d,'(?ms)^        public void Draw\(.*?^        }').Value
Require ($draw -match '(?s)DrawSettingsList\(.*?DrawImportExportFooter\(.*?DrawContextualHint\(' -and $draw -notmatch 'BeginScrollView') 'Hint must be outside the scrolling list'
Require ($f.IndexOf('ContextualHintLabel =') -ge 0 -and $f.IndexOf('ContextualHintLabel =') -lt $f.IndexOf('pageOptions.ConfigureDrawer?.Invoke(')) 'ConfigureDrawer must own the final hint'
[xml]$lang = Get-Content -Raw "$root/Languages/English/Keyed/Spine.xml"
foreach ($suffix in 'ContextualHint','ContextualHint_Tooltip','Gesture_AltClick','Gesture_CtrlShiftClick','Gesture_MiddleClick','Gesture_Current') {
    Require ($null -ne $lang.SelectSingleNode("/LanguageData/Spine_Settings_UI_$suffix")) "Missing translation $suffix"
}
Require ($widgets -match '(?s)\[System\.Runtime\.CompilerServices\.MethodImpl\(System\.Runtime\.CompilerServices\.MethodImplOptions\.NoInlining\)\]\s*private static void DrawSectionHeader\(\s*Rect rect,\s*Rect labelBounds,\s*string label,\s*Color\? color,\s*bool lightStyle\)') 'BWT section prefix resolves the five-argument overload and binds labelBounds by name'
Require ($widgets -match '(?s)if \(treeHeading\)\s*DrawSectionHeaderCore\(rect, labelBounds, label, color, lightStyle, treeHeading: true\);\s*else\s*DrawSectionHeader\(rect, labelBounds, label, color, lightStyle\);') 'Legacy section drawing must pass through the BWT patch target'
Require ($widgets -match 'DrawSubheader\(Rect rect, string label, Color\? color(?: = null)?\)') 'BWT subheader binding changed'
Require ($d -match 'private void DrawSettingsList\(\s*Rect rect,\s*object settingsObject,\s*ref SettingsViewMode viewMode,\s*Action onSettingsChanged\)') 'BWT list binding changed'
foreach ($field in 'string _searchQuery','SettingsFilterDefinition _activeFilter','SettingsFilterDefinition _toolbarFilter') {
    Require ($d.Contains("private $field")) "Missing BWT field $field"
}
$filters = ReadSource 'SettingsFramework/SettingsFilterDefinition'
Require ($filters.Contains('public string[] NavigationParentIds;') -and $filters.Contains('"Spine.Settings.PrimaryNavigation"') -and $d.Contains('"Spine.Settings.Context.Advanced"')) 'Navigation protocol changed'
$baseFiles = @(git -C $root ls-tree -r --name-only a624ce6 -- Source/Spine)
Require ($baseFiles.Count -gt 0) 'Cannot read base file inventory'
foreach ($file in Get-ChildItem "$root/Source/Spine" -Recurse -File) {
    $relative = [IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
    Require ($baseFiles -ccontains $relative) "New mirror file $relative"
}
'PASS: contextual gestures, hint placement and BWT bindings'

#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$SpineDll,
    [Parameter(Mandatory)][string]$ManagedDir,
    [Parameter(Mandatory)][string]$HarmonyPath
)
$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $ManagedDir).Path
$runtime = [Runtime.Loader.AssemblyLoadContext]::new('Waylith clip fixture')
$resolve = {
    param($context, $name)
    $path = Join-Path $managed ($name.Name + '.dll')
    if (Test-Path -LiteralPath $path) { return $context.LoadFromAssemblyPath($path) }
    return $null
}.GetNewClosure() -as [Func[Runtime.Loader.AssemblyLoadContext,Reflection.AssemblyName,Reflection.Assembly]]
$runtime.add_Resolving($resolve)
$null = $runtime.LoadFromAssemblyPath((Resolve-Path -LiteralPath $HarmonyPath).Path)
$engine = $runtime.LoadFromAssemblyPath((Join-Path $managed 'RimWorld.dll'))
$stubs = $runtime.LoadFromAssemblyPath((Join-Path $managed 'UnityStubs.dll'))
$spine = $runtime.LoadFromAssemblyPath((Resolve-Path -LiteralPath $SpineDll).Path)

[Reflection.BindingFlags]$members = 'Instance,Static,Public,NonPublic'
$gui = $stubs.GetType('UnityEngine.GUI', $true)
$rect = $stubs.GetType('UnityEngine.Rect', $true)
$vector = $stubs.GetType('UnityEngine.Vector2', $true)
$group = $gui.GetMethod('BeginGroup', [type[]]@($rect))
$endGroup = $gui.GetMethod('EndGroup', [type[]]@())
$guiStyle = $stubs.GetType('UnityEngine.GUIStyle', $true)
$none = $guiStyle.GetProperty('none').GetValue($null)
$beginScroll = $gui.GetMethod('BeginScrollView', [type[]]@($rect,$vector,$rect,$guiStyle,$guiStyle))
$endScroll = $gui.GetMethod('EndScrollView', [type[]]@([bool]))
$vector3 = $stubs.GetType('UnityEngine.Vector3', $true)
$matrix = $stubs.GetType('UnityEngine.Matrix4x4', $true)
$matrixScale = $matrix.GetMethod('Scale', [type[]]@($vector3))
$current = $stubs.GetType('UnityStubs.Gui.GuiBackend', $true).GetProperty('Current')
$backendType = $engine.GetType('RimWorldWaylith.Imgui.ImGuiGuiBackend', $true)
$backend = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($backendType)
foreach ($name in 'offsetStack','hitClipStack','openGroups') {
    $field = $backendType.GetField($name, $members)
    $field.SetValue($backend, [Activator]::CreateInstance($field.FieldType))
}
$backendType.GetField('frameActive', $members).SetValue($backend, $true)
$current.SetValue($null, $backend)
$service = $spine.GetType('Spine.UI.ContextualSettings.ContextualSettingsService', $true)
$screen = $service.GetMethod('ScreenRect', $members)
$binding = $service.GetMethod('TryGetBindingRects', $members)
$settingsClip = $service.GetField('SettingsClip', $members)
$toScreen = $backendType.GetMethod('ToScreen', $members)
$assertions = 0

function Rect([single]$x,[single]$y,[single]$w,[single]$h) {
    [Activator]::CreateInstance($rect, [object[]]@($x,$y,$w,$h))
}
function Vector([single]$x,[single]$y) {
    [Activator]::CreateInstance($vector, [object[]]@($x,$y))
}
function Get-Binding($local) {
    $argsForBinding = @($local, $null, $null)
    $bound = $binding.Invoke($null, $argsForBinding)
    [pscustomobject]@{ Bound = $bound; Visible = $argsForBinding[1]; Screen = $argsForBinding[2] }
}
function Assert-That([bool]$condition, [string]$message) {
    if (!$condition) { throw "Scale ${scale}: $message" }
    $script:assertions++
}
function Assert-Rect($actual, $expected) {
    Assert-That ($actual.x -eq $expected.x -and $actual.y -eq $expected.y -and
        $actual.width -eq $expected.width -and $actual.height -eq $expected.height) "Expected $expected. Got $actual."
}
function Screen-Point([single]$x, [single]$y) {
    $point = $toScreen.Invoke($backend, @($x,$y))
    Vector $point.X $point.Y
}

try {
    foreach ($scale in [single[]]@(1,1.25,1.5,2)) {
        $scaling = [Activator]::CreateInstance($vector3, [object[]]@($scale,$scale,[single]1))
        $gui.GetProperty('matrix').SetValue($null, $matrixScale.Invoke($null, @($scaling)))

        $group.Invoke($null, @((Rect 200 100 600 400)))
        $header = Get-Binding (Rect 10 10 100 30)
        Assert-That ($header.Bound -and $header.Screen.Contains((Screen-Point 20 20))) 'Visible header missed.'
        $group.Invoke($null, @((Rect 12 0 320 250)))

        $viewport = Rect 0 50 300 100
        $settingsClip.SetValue($null, $screen.Invoke($null, @($viewport)))
        $null = $beginScroll.Invoke($null, @($viewport,(Vector 0 60),(Rect 0 0 300 300),$none,$none))
        $full = Get-Binding (Rect 4 64 150 14)
        Assert-That ($full.Bound -and $full.Screen.Contains((Screen-Point 10 70))) 'Visible scrolled control missed.'
        $partial = Get-Binding (Rect 4 55 150 14)
        Assert-That $partial.Bound 'Partially visible control was rejected.'
        Assert-Rect $partial.Visible (Rect 4 60 150 9)
        Assert-That ([Math]::Abs($partial.Screen.height - 9*$scale) -lt 0.001) 'Partial clip was scaled incorrectly.'
        Assert-That (!$partial.Screen.Contains((Screen-Point 10 57)) -and $partial.Screen.Contains((Screen-Point 10 63))) 'Partial control hit outside its clip or missed inside.'
        Assert-That (!(Get-Binding (Rect 4 35 150 14)).Bound) 'A scrolled-off body row could compete with the header.'
        $endScroll.Invoke($null, @($false))
        $settingsClip.SetValue($null, $null)
        $endGroup.Invoke($null, $null)
        Assert-Rect (Get-Binding (Rect 10 10 100 30)).Screen $header.Screen
        $endGroup.Invoke($null, $null)
        "PASS scale $scale"
    }
} finally {
    $current.SetValue($null, $null)
    $runtime.remove_Resolving($resolve)
}
"PASS: real Waylith window, nested group and scroll view ($assertions assertions)."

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
$textLayout = $backendType.GetField('textLayout', $members)
$textLayout.SetValue($backend, [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($textLayout.FieldType))
$backendType.GetField('frameActive', $members).SetValue($backend, $true)
$current.SetValue($null, $backend)
$service = $spine.GetType('Spine.UI.ContextualSettings.ContextualSettingsService', $true)
$screen = $service.GetMethod('ScreenRect', $members)
$binding = $service.GetMethod('TryGetBindingRects', $members)
$settingsClip = $service.GetField('SettingsClip', $members)
$toScreen = $backendType.GetMethod('ToScreen', $members)
$toGui = $backendType.GetMethod('ToGui', $members)
$bind = $service.GetMethod('Bind', $members)
$instance = $service.GetField('Instance', $members).GetValue($null)
$router = $service.GetField('router', $members).GetValue($instance)
$registrationCount = $router.GetType().GetProperty('RegistrationCount', $members)
$consumerId = 'Spine.Tests.Clip'
$router.GetType().GetMethod('Acquire', $members).Invoke($router, @($consumerId))
$drawerType = $spine.GetType('Spine.UI.SettingsFramework.SettingsListDrawer', $true)
$gestureMenuPosition = $drawerType.GetMethod('GestureMenuPosition', $members)
$snap = $drawerType.GetMethod('SnapViewport', $members)
$game = $runtime.LoadFromAssemblyPath((Join-Path $managed 'Assembly-CSharp.dll'))
$prefsData = $game.GetType('Verse.Prefs', $true).GetField('data', $members)
$prefs = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($prefsData.FieldType)
$prefsData.SetValue($null, $prefs)
$uiScale = $prefs.GetType().GetField('uiScale', $members)
$drawer = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($drawerType)
$consumer = $service.GetNestedType('ConsumerRegistration', $members).
    GetConstructors($members)[0].Invoke(@($consumerId, $null, $drawer, [object]::new()))
$targetFactory = $bind.GetParameters()[2].ParameterType.GetMethod('Exact')
$options = [Activator]::CreateInstance($bind.GetParameters()[3].ParameterType)
$eventType = $stubs.GetType('UnityEngine.Event', $true)
$currentEvent = $eventType.GetProperty('current')
$repaint = [Activator]::CreateInstance($eventType)
$repaint.type = [Enum]::Parse($eventType.GetProperty('type').PropertyType, 'Repaint')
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
function Assert-Registration($local, [string]$name, [bool]$expected) {
    $target = $targetFactory.Invoke($null, @("$scale.$name", $null))
    $count = $registrationCount.GetValue($router)
    $currentEvent.SetValue($null, $repaint)
    try {
        $null = $bind.Invoke($instance, @($consumer, $local, $target, $options))
    } finally {
        $currentEvent.SetValue($null, $null)
    }
    Assert-That (($registrationCount.GetValue($router) - $count) -eq [int]$expected) "Unexpected Repaint registration for $name."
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
function Rendered-Rect($local) {
    $min = Screen-Point $local.xMin $local.yMin
    $max = Screen-Point $local.xMax $local.yMax
    Rect $min.x $min.y ($max.x - $min.x) ($max.y - $min.y)
}

try {
    foreach ($scale in [single[]]@(1,1.25,1.5,2)) {
        $uiScale.SetValue($prefs, $scale)
        $scaling = [Activator]::CreateInstance($vector3, [object[]]@($scale,$scale,[single]1))
        $gui.GetProperty('matrix').SetValue($null, $matrixScale.Invoke($null, @($scaling)))

        $group.Invoke($null, @((Rect 200 100 600 400)))
        $headerRect = Rect 10 10 100 30
        $renderedHeader = Rendered-Rect $headerRect
        $header = Get-Binding $headerRect
        Assert-That ($header.Bound -and $header.Screen.Contains((Screen-Point 20 20))) 'Visible header missed.'
        Assert-Rect $header.Screen $renderedHeader
        Assert-Registration $headerRect 'header' $true
        $group.Invoke($null, @((Rect 12 0 320 250)))
        $hint = Screen-Point 18 25
        $menu = $gestureMenuPosition.Invoke($null, @((Vector 18 25),[single]60,$scale))
        Assert-That ([Math]::Abs($menu.x - $hint.x / $scale) -lt 0.001 -and
            [Math]::Abs($menu.y - ($hint.y / $scale - 62)) -lt 0.001) 'Gesture menu is detached from the rendered hint.'
        $tallMenu = $gestureMenuPosition.Invoke($null, @((Vector 18 25),[single]250,$scale))
        Assert-That ($tallMenu.y -eq 0) 'Gesture menu crossed the top of the screen.'

        $fractional = Rect 11.2 13.7 120.35 49.5
        $snapRect = $snap.Invoke($null, @($fractional))
        foreach ($edge in @(@($fractional.min,$snapRect.min),@($fractional.max,$snapRect.max))) {
            $before = Screen-Point $edge[0].x $edge[0].y
            $after = Screen-Point $edge[1].x $edge[1].y
            Assert-That ([Math]::Abs($after.x - [Math]::Round($before.x, [MidpointRounding]::AwayFromZero)) -lt 0.001 -and
                [Math]::Abs($after.y - [Math]::Round($before.y, [MidpointRounding]::AwayFromZero)) -lt 0.001) 'Viewport did not snap to physical pixels.'
        }

        $viewport = Rect 0 50 300 100
        $viewportStart = Screen-Point $viewport.x $viewport.y
        $pageClip = Rect 0 55 300 90
        $renderedPageClip = Rendered-Rect $pageClip
        $explicitClip = $screen.Invoke($null, @($pageClip))
        Assert-Rect $explicitClip $renderedPageClip
        $null = $beginScroll.Invoke($null, @($viewport,(Vector 0 60),(Rect 0 0 300 300),$none,$none))
        $full = Get-Binding (Rect 4 64 150 14)
        Assert-That ($full.Bound -and $full.Screen.Contains((Screen-Point 10 70))) 'Visible scrolled control missed.'
        Assert-Registration (Rect 4 64 150 14) 'visible-row' $true
        $partial = Get-Binding (Rect 4 55 150 14)
        Assert-That $partial.Bound 'Partially visible control was rejected.'
        # Waylith snaps the scroll offset to physical pixels. Ask its inverse transform
        # where the viewport edge falls after that snap.
        $localStart = $toGui.Invoke($backend, @($viewportStart.x, $viewportStart.y))
        Assert-That ([Math]::Abs($partial.Visible.y - $localStart.Y) -lt 0.001 -and
            [Math]::Abs($partial.Visible.yMax - 69) -lt 0.001) 'Partial control has the wrong local bounds.'
        $rowEnd = Screen-Point 4 69
        Assert-That ([Math]::Abs($partial.Screen.yMin - $viewportStart.y) -lt 0.001 -and
            [Math]::Abs($partial.Screen.yMax - $rowEnd.y) -lt 0.001) 'Partial clip was scaled incorrectly.'
        Assert-That (!$partial.Screen.Contains((Screen-Point 10 57)) -and $partial.Screen.Contains((Screen-Point 10 63))) 'Partial control hit outside its clip or missed inside.'
        Assert-That (!(Get-Binding (Rect 4 35 150 14)).Bound) 'A scrolled-off body row could compete with the header.'
        Assert-Registration (Rect 4 35 150 14) 'hidden-row' $false
        $settingsClip.SetValue($null, $explicitClip)
        $visibleWithPageClip = Get-Binding (Rect 4 64 150 14)
        Assert-That ($visibleWithPageClip.Bound -and
            [Math]::Abs($visibleWithPageClip.Screen.yMin - $renderedPageClip.yMin) -lt 0.001) 'Explicit settings clip was lost.'
        $settingsClip.SetValue($null, $null)
        $endScroll.Invoke($null, @($false))
        $endGroup.Invoke($null, $null)
        Assert-Rect (Get-Binding $headerRect).Screen $renderedHeader
        $endGroup.Invoke($null, $null)
        "PASS scale $scale"
    }
} finally {
    $current.SetValue($null, $null)
    $runtime.remove_Resolving($resolve)
}
"PASS: real Waylith window, nested group and scroll view ($assertions assertions)."

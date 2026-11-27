#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$CecilPath,
    [Parameter(Mandatory)][string]$ManagedDir,
    [Parameter(Mandatory)][string]$SpineDll,
    [Parameter(Mandatory)][string]$HarmonyPath
)
$ErrorActionPreference = 'Stop'
Add-Type -Path $CecilPath
$managed = (Resolve-Path -LiteralPath $ManagedDir).Path
$runtime = [Runtime.Loader.AssemblyLoadContext]::new('Legacy screen coordinates fixture')
$resolve = {
    param($context, $name)
    $path = Join-Path $managed ($name.Name + '.dll')
    if (Test-Path -LiteralPath $path) { return $context.LoadFromAssemblyPath($path) }
    return $null
}.GetNewClosure() -as [Func[Runtime.Loader.AssemblyLoadContext,Reflection.AssemblyName,Reflection.Assembly]]
$runtime.add_Resolving($resolve)
[Reflection.BindingFlags]$members = 'Static,Instance,Public,NonPublic'

# Substitute the Unity calls that need native IMGUI. In 1.6
# the GUI matrix transforms the point before the current group's UI offset
# is added. The test runs the real Verse.UI wrapper and built Spine methods.
$imgui = [Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $managed 'UnityEngine.IMGUIModule.dll'))
$core = [Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $managed 'UnityEngine.CoreModule.dll'))
$image = [IO.MemoryStream]::new()
try {
    $utility = $imgui.GetType('UnityEngine.GUIUtility')
    $initializer = $utility.Methods | Where-Object Name -eq '.cctor'
    $initializer.Body = [Mono.Cecil.Cil.MethodBody]::new($initializer)
    $initializer.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    $convert = $utility.Methods | Where-Object {
        $_.Name -eq 'GUIToScreenPoint' -and $_.Parameters[0].ParameterType.FullName -eq 'UnityEngine.Vector2'
    } | Select-Object -First 1
    $vectorDef = $core.GetType('UnityEngine.Vector2')
    $origin = [Mono.Cecil.FieldDefinition]::new('TestOrigin', 'Public,Static', $convert.ReturnType)
    $scaleField = [Mono.Cecil.FieldDefinition]::new('TestScale', 'Public,Static', $imgui.TypeSystem.Single)
    $utility.Fields.Add($origin)
    $utility.Fields.Add($scaleField)
    $multiply = $vectorDef.Methods | Where-Object {
        $_.Name -eq 'op_Multiply' -and $_.Parameters[0].ParameterType.FullName -eq 'UnityEngine.Vector2' -and
            $_.Parameters[1].ParameterType.FullName -eq 'System.Single'
    }
    $add = $vectorDef.Methods | Where-Object Name -eq 'op_Addition'
    $convert.Body = [Mono.Cecil.Cil.MethodBody]::new($convert)
    $il = $convert.Body.GetILProcessor()
    $ops = [Mono.Cecil.Cil.OpCodes]
    $il.Emit($ops::Ldarg_0)
    $il.Emit($ops::Ldsfld, [Mono.Cecil.FieldReference]$scaleField)
    $il.Emit($ops::Call, $imgui.ImportReference([Mono.Cecil.MethodReference]$multiply))
    $il.Emit($ops::Ldsfld, [Mono.Cecil.FieldReference]$origin)
    $il.Emit($ops::Call, $imgui.ImportReference([Mono.Cecil.MethodReference]$add))
    $il.Emit($ops::Ret)
    $guiClip = $imgui.GetType('UnityEngine.GUIClip')
    $visible = $guiClip.Methods | Where-Object Name -eq 'get_visibleRect'
    $visibleRect = [Mono.Cecil.FieldDefinition]::new('TestVisibleRect', 'Public,Static', $visible.ReturnType)
    $guiClip.Fields.Add($visibleRect)
    $visible.Body = [Mono.Cecil.Cil.MethodBody]::new($visible)
    $clipIL = $visible.Body.GetILProcessor()
    $clipIL.Emit($ops::Ldsfld, [Mono.Cecil.FieldReference]$visibleRect)
    $clipIL.Emit($ops::Ret)
    $imgui.Write($image)
    $image.Position = 0
    $unity = $runtime.LoadFromStream($image)
    $guiUtility = $unity.GetType('UnityEngine.GUIUtility', $true)
    $null = $runtime.LoadFromAssemblyPath((Resolve-Path -LiteralPath $HarmonyPath).Path)
    $engine = $runtime.LoadFromAssemblyPath((Join-Path $managed 'Assembly-CSharp.dll'))
    $spine = $runtime.LoadFromAssemblyPath((Resolve-Path -LiteralPath $SpineDll).Path)
    $prefsData = $engine.GetType('Verse.Prefs', $true).GetField('data', $members)
    $prefs = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($prefsData.FieldType)
    $prefsData.SetValue($null, $prefs)
    $uiScale = $prefs.GetType().GetField('uiScale', $members)
    $vector = $guiUtility.GetField('TestOrigin').FieldType
    $rect = $vector.Assembly.GetType('UnityEngine.Rect', $true)
    $service = $spine.GetType('Spine.UI.ContextualSettings.ContextualSettingsService', $true)
    $screen = $service.GetMethod('ScreenRect', $members)
    $clip = $service.GetField('SettingsClip', $members)
    $bind = $service.GetMethod('TryGetBindingRects', $members)
    $drawer = $spine.GetType('Spine.UI.SettingsFramework.SettingsListDrawer', $true)
    $gesture = $drawer.GetMethod('GestureMenuPosition', $members)
    $snap = $drawer.GetMethod('SnapViewport', $members)

    function Rect([single]$x, [single]$y, [single]$width, [single]$height) {
        [Activator]::CreateInstance($rect, [object[]]@($x,$y,$width,$height))
    }
    function Vector([single]$x, [single]$y) {
        [Activator]::CreateInstance($vector, [object[]]@($x,$y))
    }
    function Set-Origin([single]$x, [single]$y) {
        $guiUtility.GetField('TestOrigin').SetValue($null, (Vector $x $y))
    }
    function Assert-Near([single]$actual, [single]$expected, [string]$name) {
        if ([Math]::Abs($actual - $expected) -gt 0.001) {
            throw "Scale ${scale}: $name expected $expected, got $actual."
        }
        $script:assertions++
    }
    # Keep the native clip wide so the test isolates the cross-group SettingsClip.
    $unity.GetType('UnityEngine.GUIClip', $true).GetField('TestVisibleRect').
        SetValue($null, (Rect -1000 -1000 4000 4000))
    $assertions = 0
    foreach ($scale in [single[]]@(1,1.25,1.5,2)) {
        $uiScale.SetValue($prefs, $scale)
        $guiUtility.GetField('TestScale').SetValue($null, $scale)
        Set-Origin 337 101
        $hint = $screen.Invoke($null, @((Rect 0 602 540 22)))
        Assert-Near $hint.x (337 * $scale) 'hint left edge (pixels)'
        Assert-Near $hint.y (703 * $scale) 'hint top edge (pixels)'
        Assert-Near $hint.xMax (877 * $scale) 'hint right edge (pixels)'
        Assert-Near $hint.yMax (725 * $scale) 'hint bottom edge (pixels)'
        $menu = $gesture.Invoke($null, @((Vector 0 602),[single]88,$scale))
        Assert-Near $menu.x 337 'menu left edge (UI)'
        Assert-Near ($menu.y + 88) 701 'menu bottom edge (UI)'

        $viewport = $snap.Invoke($null, @((Rect 11.2 13.7 120.35 49.5)))
        # Project the returned local edges from the known vanilla group origin.
        Assert-Near ((337 + $viewport.xMin) * $scale) ([Math]::Round(348.2 * $scale, [MidpointRounding]::AwayFromZero)) 'snapped left edge'
        Assert-Near ((101 + $viewport.yMin) * $scale) ([Math]::Round(114.7 * $scale, [MidpointRounding]::AwayFromZero)) 'snapped top edge'
        Assert-Near ((337 + $viewport.xMax) * $scale) ([Math]::Round(468.55 * $scale, [MidpointRounding]::AwayFromZero)) 'snapped right edge'
        Assert-Near ((101 + $viewport.yMax) * $scale) ([Math]::Round(164.2 * $scale, [MidpointRounding]::AwayFromZero)) 'snapped bottom edge'

        $pageClip = $screen.Invoke($null, @((Rect 20 40 190 80)))
        Assert-Near $pageClip.xMin (357 * $scale) 'page clip left edge'
        Assert-Near $pageClip.yMin (141 * $scale) 'page clip top edge'
        Assert-Near $pageClip.xMax (547 * $scale) 'page clip right edge'
        Assert-Near $pageClip.yMax (221 * $scale) 'page clip bottom edge'
        $clip.SetValue($null, $pageClip)
        Set-Origin 357 81 # Nested scrolling content is offset 60 UI units above the viewport.
        $partial = @((Rect 5 55 70 14), $null, $null)
        if (!$bind.Invoke($null, $partial)) { throw "Scale ${scale}: partially visible row did not bind." }
        Assert-Near $partial[2].yMin (141 * $scale) 'clipped row top edge'
        Assert-Near $partial[2].yMax (150 * $scale) 'clipped row bottom edge'
        if ($bind.Invoke($null, @((Rect 5 35 70 14), $null, $null))) {
            throw "Scale ${scale}: scrolled-off row bound."
        }
        $script:assertions += 2
        $clip.SetValue($null, $null)
        "PASS scale $scale"
    }
    "PASS: legacy UI wrapper with nested scroll clip, menu and pixel snap ($assertions assertions)."
} finally {
    $image.Dispose()
    $imgui.Dispose()
    $core.Dispose()
    $runtime.remove_Resolving($resolve)
}

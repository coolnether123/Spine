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
$runtime = [Runtime.Loader.AssemblyLoadContext]::new('Numeric control naming fixture')
$resolve = {
    param($context, $name)
    $path = Join-Path $managed ($name.Name + '.dll')
    if (Test-Path -LiteralPath $path) { return $context.LoadFromAssemblyPath($path) }
    return $null
}.GetNewClosure() -as [Func[Runtime.Loader.AssemblyLoadContext,Reflection.AssemblyName,Reflection.Assembly]]
$runtime.add_Resolving($resolve)
$gamePath = Join-Path $managed 'Assembly-CSharp.dll'
$definition = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($gamePath)
try {
    $null = $runtime.LoadFromAssemblyPath((Resolve-Path -LiteralPath $HarmonyPath).Path)
    $game = $runtime.LoadFromAssemblyPath($gamePath)
    $spine = $runtime.LoadFromAssemblyPath((Resolve-Path -LiteralPath $SpineDll).Path)
    $widgets = $game.GetType('Verse.Widgets', $true)
    $numeric = $widgets.GetMethod('TextFieldNumeric')
    $rect = $numeric.GetParameters()[0].ParameterType
    $nameMethod = $spine.GetType('Spine.UI.SettingsFramework.SettingWidgets', $true).
        GetMethod('NumericControlName', [Reflection.BindingFlags]'Static,NonPublic')
    $instructions = $definition.MainModule.GetType('Verse.Widgets').Methods |
        Where-Object { $_.Name -eq 'TextFieldNumeric' } |
        ForEach-Object { $_.Body.Instructions }
    $sink = $instructions | Where-Object {
        $_.OpCode.Code -eq 'Call' -and $_.Operand.FullName -eq 'System.Void UnityEngine.GUI::SetNextControlName(System.String)'
    } | Select-Object -First 1
    $entry = $instructions | Where-Object {
        $_.OpCode.FlowControl -eq 'Cond_Branch' -and $_.Operand.OpCode.Code -eq 'Ldstr' -and
            $_.Operand.Offset -lt $sink.Offset
    } | Select-Object -First 1
    if (!$sink -or !$entry) { throw 'Could not find the engine numeric control naming block.' }

    # Execute the engine's naming instructions up to the Unity GUI call.
    # Return its argument so the stock 1.6 test does not require native IMGUI.
    $code = [Reflection.Emit.DynamicMethod]::new('ReadEngineControlName', [string], [type[]]@($rect))
    $il = $code.GetILGenerator()
    $null = $il.DeclareLocal([string])
    $null = $il.DeclareLocal([single])
    $ops = [Reflection.Emit.OpCodes]
    for ($instruction = $entry.Operand; $instruction.Offset -lt $sink.Offset; $instruction = $instruction.Next) {
        switch ($instruction.OpCode.Code) {
            'Ldstr' { $il.Emit($ops::Ldstr, [string]$instruction.Operand) }
            'Ldarga_S' { $il.Emit($ops::Ldarga_S, [byte]$instruction.Operand.Index) }
            'Stloc_1' { $il.Emit($ops::Stloc_1) }
            'Ldloca_S' { $il.Emit($ops::Ldloca_S, [byte]$instruction.Operand.Index) }
            'Call' {
                $method = $game.ManifestModule.ResolveMethod($instruction.Operand.MetadataToken.ToInt32())
                $il.Emit($ops::Call, [Reflection.MethodInfo]$method)
            }
            default { throw "Unexpected numeric control naming instruction: $instruction" }
        }
    }
    $il.Emit($ops::Ret)

    $names = @()
    foreach ($coordinates in @(@(15.6, 26.2), @(-11.2, 124.8), @(75.1, -9.6))) {
        $row = [Activator]::CreateInstance($rect, [object[]]@([single]$coordinates[0],[single]$coordinates[1],[single]80,[single]24))
        $engineName = $code.Invoke($null, @($row))
        $spineName = $nameMethod.Invoke($null, @($row))
        if ($engineName -cne $spineName) { throw "Spine tracked '$spineName' but RimWorld named the control '$engineName'." }
        $names += $engineName
    }
    "PASS: real TextFieldNumeric naming IL matches Spine (3 assertions)."
    & "$PSScriptRoot/Test-SettingsViewportBehavior.ps1" -EngineNumericNames $names
} finally {
    $definition.Dispose()
    $runtime.remove_Resolving($resolve)
}

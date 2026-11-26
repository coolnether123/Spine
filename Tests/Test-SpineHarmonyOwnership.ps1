#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$AssemblyPath,
    [Parameter(Mandatory)][string]$OldAssemblyPath,
    [Parameter(Mandatory)][string]$ManagedDir,
    [Parameter(Mandatory)][string]$HarmonyPath,
    [Parameter(Mandatory)][string]$CecilPath,
    [Parameter(Mandatory)][string]$OutputRoot
)
$ErrorActionPreference = 'Stop'

$managed = (Resolve-Path -LiteralPath $ManagedDir).Path
$harmonyDll = (Resolve-Path -LiteralPath $HarmonyPath).Path
$sourceDll = (Resolve-Path -LiteralPath $AssemblyPath).Path
$oldDll = (Resolve-Path -LiteralPath $OldAssemblyPath).Path
$context = [Runtime.Loader.AssemblyLoadContext]::Default
$resolveManaged = {
    param($context, $name)
    $candidate = Join-Path $managed ($name.Name + '.dll')
    if (Test-Path -LiteralPath $candidate -PathType Leaf) {
        return $context.LoadFromAssemblyPath($candidate)
    }
    return $null
}.GetNewClosure() -as [Func[Runtime.Loader.AssemblyLoadContext,Reflection.AssemblyName,Reflection.Assembly]]
$context.add_Resolving($resolveManaged)
try {
    $null = $context.LoadFromAssemblyPath($harmonyDll)
    $game = $context.LoadFromAssemblyPath((Join-Path $managed 'Assembly-CSharp.dll'))
    $rootUpdate = [HarmonyLib.AccessTools]::Method($game.GetType('Verse.Root', $true), 'Update')
    Add-Type -ReferencedAssemblies $game.Location -CompilerOptions '/nowarn:1701,1702' -TypeDefinition @'
public sealed class OwnershipTestMod : Verse.Mod
{
    public OwnershipTestMod() : base(null) {}
}
'@
    $consumer = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([OwnershipTestMod])
    $settings = [object]::new()
    Add-Type -Path $CecilPath
    $copies = foreach ($name in 'standalone', 'embedded', 'legacy') {
        $directory = (New-Item -ItemType Directory -Path (Join-Path $OutputRoot $name) -Force).FullName
        $dll = Join-Path $directory 'Spine.dll'
        if ($name -ne 'standalone') {
            $inputDll = if ($name -eq 'legacy') { $oldDll } else { $sourceDll }
            $embedded = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($inputDll)
            try {
                $embedded.Name.Name = "Spine.$name.OwnerFixture"
                $embedded.MainModule.Mvid = [guid]::NewGuid()
                $embedded.Write($dll)
            } finally {
                $embedded.Dispose()
            }
        } else {
            Copy-Item -LiteralPath $sourceDll -Destination $dll -Force
        }
        $context.LoadFromAssemblyPath($dll)
    }
    if (@($copies | ForEach-Object FullName | Sort-Object -Unique).Count -ne 3) {
        throw 'Expected three independently loaded Spine copies.'
    }

    Add-Type 'public static class UnrelatedRootPatch { public static void Postfix() {} }'
    $other = [HarmonyLib.Harmony]::new('Spine.Tests.Unrelated')
    $otherPatch = [HarmonyLib.HarmonyMethod]::new([UnrelatedRootPatch].GetMethod('Postfix'))
    $null = $other.Patch($rootUpdate, $null, $otherPatch)
    try {
        foreach ($second in 1, 2) {
            $pair = @($copies[0], $copies[$second])
            foreach ($first in 0, 1) {
                $leases = @()
                try {
                    foreach ($copy in $pair) {
                        $serviceType = $copy.GetType('Spine.UI.ContextualSettings.ContextualSettingsService', $true)
                        $service = $serviceType.GetField('Instance', 'Static,NonPublic').GetValue($null)
                        $drawerType = $copy.GetType('Spine.UI.SettingsFramework.SettingsListDrawer', $true)
                        $drawer = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($drawerType)
                        try {
                            $leases += $service.Acquire('Spine.Tests.Page', $consumer, $drawer, $settings)
                        } catch {
                            throw "Acquiring a lease from $($copy.FullName) failed: $($_.Exception.GetBaseException().ToString())"
                        }
                    }
                    $owners = @([HarmonyLib.Harmony]::GetPatchInfo($rootUpdate).Postfixes)
                    if ($owners.Count -ne 3 -or @($owners.owner | Sort-Object -Unique).Count -ne 3) {
                        throw 'Expected a separate Root.Update owner for each Spine copy and the unrelated patch.'
                    }
                    if ($pair[1] -eq $copies[2] -and 'CoolNether123.Spine.ContextualSettings' -notin $owners.owner) {
                        throw 'The old-copy fixture must exercise the released fixed Harmony owner.'
                    }
                    $leases[$first].Dispose()
                    $remaining = @([HarmonyLib.Harmony]::GetPatchInfo($rootUpdate).Postfixes)
                    if ($remaining.Count -ne 2 -or 'Spine.Tests.Unrelated' -notin $remaining.owner -or
                        ![object]::ReferenceEquals(($remaining | Where-Object owner -ne 'Spine.Tests.Unrelated').PatchMethod.DeclaringType.Assembly, $pair[1 - $first])) {
                        throw "Releasing copy $first removed another patch. Count $($remaining.Count). Owners: $($remaining.owner -join ", ")."
                    }
                    $leases[1 - $first].Dispose()
                    $remaining = @([HarmonyLib.Harmony]::GetPatchInfo($rootUpdate).Postfixes)
                    if ($remaining.Count -ne 1 -or $remaining[0].owner -ne 'Spine.Tests.Unrelated') {
                        throw "Releasing both copies must leave the unrelated patch. Order $first. Count $($remaining.Count). Owners: $($remaining.owner -join ', ')."
                    }
                } finally {
                    foreach ($lease in $leases) { $lease.Dispose() }
                }
            }
        }
    } finally {
        $other.Unpatch($rootUpdate, [HarmonyLib.HarmonyPatchType]::Postfix, 'Spine.Tests.Unrelated')
    }
} finally {
    $context.remove_Resolving($resolveManaged)
}

'PASS: new/new and old/new Spine pairs retain independent Root.Update patches in both release orders (15 assertions).'

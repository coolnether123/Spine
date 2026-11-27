#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$AssemblyPath,
    [Parameter(Mandatory)][string]$ManagedDir,
    [Parameter(Mandatory)][string]$HarmonyPath,
    [Parameter(Mandatory)][string]$CecilPath,
    [Parameter(Mandatory)][string]$OutputRoot
)
$ErrorActionPreference = 'Stop'
$script:assertions = 0
function Assert-That([bool]$condition, [string]$message) {
    if (!$condition) { throw $message }
    $script:assertions++
}

$managed = (Resolve-Path -LiteralPath $ManagedDir).Path
$hostContext = [Runtime.Loader.AssemblyLoadContext]::Default
$context = [Runtime.Loader.AssemblyLoadContext]::new("Spine installer game dependencies")
$harmonyDll = (Resolve-Path -LiteralPath $HarmonyPath).Path
$harmony = $hostContext.LoadFromAssemblyPath($harmonyDll)
$resolveManaged = {
    param($context, $name)
    if ($name.Name -eq $harmony.GetName().Name) { return $harmony }
    $candidate = Join-Path $managed ($name.Name + '.dll')
    if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $context.LoadFromAssemblyPath($candidate) }
    return $null
}.GetNewClosure() -as [Func[Runtime.Loader.AssemblyLoadContext,Reflection.AssemblyName,Reflection.Assembly]]
$context.add_Resolving($resolveManaged)
$owner = 'Spine.Tests.Installer'
try {
    $null = $context.LoadFromAssemblyPath((Join-Path $managed 'Assembly-CSharp.dll'))
    $spine = $context.LoadFromAssemblyPath((Resolve-Path -LiteralPath $AssemblyPath).Path)
    $guard = $spine.GetType('Spine.Harmony.HarmonyUtil', $true)
    $deny = $guard.GetField('SensitiveDeny', 'Static,NonPublic').GetValue($null)
    $null = $deny.Add('TestTargets.Sensitive')
    $patching = $spine.GetType('Spine.Api.SpineApi', $true).GetProperty('Patching').GetValue($null)
    $installer = $patching.CreateInstaller($owner, '[Installer fixture]')
    $options = [Activator]::CreateInstance($spine.GetType('Spine.Harmony.HarmonyPatchOptions', $true))
    $options.Before = @('Spine.Tests.Before')
    $options.After = @('Spine.Tests.After')
    $options.Priority = 198
    $reports = [Collections.Generic.List[string]]::new()
    $options.OnResult = [Action[object,string]] { param($target,$result) $reports.Add("$target - $result") }

    Add-Type -Path $CecilPath
    $directory = (New-Item -ItemType Directory -Path (Join-Path $OutputRoot ([guid]::NewGuid())) -Force).FullName
    $fixtureDll = Join-Path $directory 'InstallerFixture.dll'
    Add-Type -OutputAssembly $fixtureDll -ReferencedAssemblies $harmonyDll -CompilerOptions '/nowarn:1701,1702' -Path "$PSScriptRoot/Fixtures/HarmonyInstaller.cs"
    $secondDll = Join-Path $directory 'InstallerFixture.Second.dll'
    $copy = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($fixtureDll)
    try {
        $copy.Name.Name = 'Spine.InstallerFixture.Second'
        $copy.MainModule.Mvid = [guid]::NewGuid()
        $copy.Write($secondDll)
    } finally {
        $copy.Dispose()
    }

    foreach ($mode in 'PatchTypeOnce','PatchAllOnce') {
        $reports.Clear()
        $path = if ($mode -eq 'PatchTypeOnce') { $fixtureDll } else { $secondDll }
        $fixture = $hostContext.LoadFromAssemblyPath($path)
        if ($mode -eq 'PatchTypeOnce') {
            foreach ($name in 'DynamicBoolPatch','IntPatch','StructPatch','BulkStructPatch','SensitivePatch','GuardedStructPatch','FailingConsumerPrepare','FailingConsumerSelector') {
                $type = $fixture.GetType($name, $true)
                $expected = $name -notin 'SensitivePatch','GuardedStructPatch','FailingConsumerPrepare','FailingConsumerSelector'
                Assert-That ($installer.PatchTypeOnce($name, $type, 1, $options) -eq $expected) "$mode returned an unexpected result for $name."
                Assert-That ($installer.PatchTypeOnce($name, $type, 1, $options) -eq $expected) "$mode did not preserve its result for $name."
            }
        } else {
            Assert-That (!$installer.PatchAllOnce($fixture, $options)) 'PatchAllOnce must report rejected patches.'
            Assert-That (!$installer.PatchAllOnce($fixture, $options)) 'PatchAllOnce did not preserve the rejection.'
        }

        $target = $fixture.GetType('TestTargets', $true)
        $bulkTarget = $fixture.GetType('BulkTargets', $true)
        Assert-That ($target.GetMethod('Bool').Invoke($null, $null)) "$mode did not patch bool."
        Assert-That ($target.GetMethod('Int').Invoke($null, $null) -eq 2) "$mode did not patch int."
        Assert-That ($target.GetMethod('Struct').Invoke($null, $null).Value -eq 2) "$mode did not patch an attribute-based struct return."
        Assert-That ($bulkTarget.GetMethod('Struct').Invoke($null, $null).Value -eq 4) "$mode did not patch a bulk struct return."
        Assert-That ($target.GetMethod('Sensitive').Invoke($null, $null) -eq 7) "$mode changed the sensitive target."
        Assert-That ($target.GetMethod('GuardedStruct').Invoke($null, $null).Value -eq 5) "$mode changed the guarded struct return."

        $dynamic = $fixture.GetType('DynamicBoolPatch', $true)
        $sensitive = $fixture.GetType('SensitivePatch', $true)
        $guarded = $fixture.GetType('GuardedStructPatch', $true)
        Assert-That ($dynamic.GetField('Resolutions').GetValue($null) -eq 1) "$mode did not resolve the injected selector once."
        Assert-That ($guarded.GetField('Resolutions').GetValue($null) -eq 1) "$mode did not resolve the guarded selector once after Prepare."
        Assert-That ($sensitive.GetField('Prepared').GetValue($null)) "$mode rejected a target before Prepare."
        Assert-That (!$sensitive.GetField('InstallAttempted').GetValue($null)) "$mode ran the sensitive postfix."
        Assert-That ($null -eq $sensitive.GetField('CleanupException').GetValue($null)) "$mode gave sensitive cleanup a rejection exception."
        Assert-That ($null -eq $guarded.GetField('CleanupException').GetValue($null)) "$mode gave struct cleanup a rejection exception."
        Assert-That (@($reports | Where-Object { $_ -match 'skipped: sensitive target' }).Count -eq 1) "$mode did not report the sensitive rejection once. $reports"
        Assert-That (@($reports | Where-Object { $_ -match 'skipped: struct-return' }).Count -eq 1) "$mode did not report the struct rejection once. $reports"
        $errors = @($reports | Where-Object { $_ -match 'error:' })
        Assert-That ($errors.Count -eq 2) "$mode did not report exactly two consumer failures. $reports"
        Assert-That ([bool]($errors -match 'FailingConsumerPrepare\.BeforeInstall: prepare fixture failure')) "$mode did not name the consumer Prepare method. $errors"
        Assert-That ([bool]($errors -match 'FailingConsumerSelector\.SelectTarget: selector fixture failure')) "$mode did not name the consumer TargetMethod. $errors"
        foreach ($method in $target.GetMethod('Bool'),$target.GetMethod('Int'),$target.GetMethod('Struct'),$bulkTarget.GetMethod('Struct')) {
            $patches = @([HarmonyLib.Harmony]::GetPatchInfo($method).Postfixes)
            Assert-That ($patches.Count -eq 1 -and $patches[0].owner -eq $owner -and
                $patches[0].priority -eq $options.Priority -and
                ($patches[0].before -join ',') -ceq ($options.Before -join ',') -and
                ($patches[0].after -join ',') -ceq ($options.After -join ',')) "$mode lost ordering options for $method."
        }
    }
} catch {
    if ($reports) { Write-Host ($reports -join [Environment]::NewLine) }
    throw
} finally {
    $context.remove_Resolving($resolveManaged)
}
"PASS: real Harmony installer with primitive, struct and guarded targets ($script:assertions assertions)."

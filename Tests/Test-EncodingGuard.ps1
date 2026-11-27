#requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputRoot)
$ErrorActionPreference = 'Stop'
$fixture = Join-Path $OutputRoot ("encoding-fixture-" + [guid]::NewGuid())
$null = New-Item -ItemType Directory -Force "$fixture/Source", "$fixture/Languages/English", "$fixture/Other"
Copy-Item -LiteralPath "$PSScriptRoot/../Source/CheckSourceEncoding.targets" -Destination "$fixture/Source/CheckSourceEncoding.targets"
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
  <Import Project="CheckSourceEncoding.targets" />
</Project>
'@ | Set-Content "$fixture/Source/Fixture.csproj"
$brokenEuro = [string][char]0xE2 + [char]0x20AC + [char]0x2122
$brokenAccent = [string][char]0xC3 + [char]0xA9
$source = "$fixture/Other/Example.cs"
$xml = "$fixture/Languages/English/Example.xml"
"// $brokenAccent" | Set-Content $source
"<LanguageData>$brokenEuro</LanguageData>" | Set-Content $xml
dotnet msbuild "$fixture/Source/Fixture.csproj" -t:CheckSpineSourceText -v:quiet *> "$fixture/encoding-rejected.log"
$status = $LASTEXITCODE
if (!$status) { throw 'Encoding guard accepted mojibake.' }
if (!(Select-String -Quiet -LiteralPath "$fixture/encoding-rejected.log" 'Example\.cs\(1(?:,0)?\).*SPINE001') -or
    !(Select-String -Quiet -LiteralPath "$fixture/encoding-rejected.log" 'Example\.xml\(1(?:,0)?\).*SPINE001')) {
    throw "Expected source and XML diagnostics. See $fixture/encoding-rejected.log."
}
"// $([char]0x203A)" | Set-Content $source
"<LanguageData>$([char]0xE9)</LanguageData>" | Set-Content $xml
dotnet msbuild "$fixture/Source/Fixture.csproj" -t:CheckSpineSourceText -v:quiet *> "$fixture/encoding-accepted.log"
if ($LASTEXITCODE) { throw "The encoding guard rejected valid UTF-8. See $fixture/encoding-accepted.log." }
'PASS: rejected mojibake in source and XML and accepted proper UTF-8 (4 assertions).'

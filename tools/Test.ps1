<#
.SYNOPSIS
Compile and run the synthetic offline tests with the Windows .NET Framework compiler.
.DESCRIPTION
This target uses in-memory CAD doubles. No CAD installation, drawing, plot
driver, network connection, account, or user profile is required.
.PARAMETER Out
Directory for the test executable and log. Relative paths use the calling
PowerShell location. Defaults to build\tests under the repository root.
.EXAMPLE
.\tools\Test.ps1
.EXAMPLE
.\tools\Test.ps1 -Out .\build\offline
#>
[CmdletBinding()]
param([string]$Out)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $Out) { $Out = Join-Path $repo 'build\tests' }
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)

$compiler = @('Framework64','Framework') | ForEach-Object {
    Join-Path $env:WINDIR "Microsoft.NET\$_\v4.0.30319\csc.exe"
} | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (-not $compiler) { throw 'The Windows .NET Framework 4.x C# compiler (csc.exe) is required.' }

# Explicit input list keeps the real host entry points out of this executable.
$files = @(
    'src\Geometry.cs'
    'src\Plan.cs'
    'src\ScaleHint.cs'
    'src\TitleProfiles.cs'
    'src\TitleCad.cs'
    'src\BatchRules.cs'
    'src\BatchPlan.cs'
    'src\FilterPreferences.cs'
    'tests\CadDoubles.cs'
    'tests\OfflineTests.cs'
) | ForEach-Object { Join-Path $repo $_ }
foreach ($file in $files) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Source not found: $file" }
}

[void][System.IO.Directory]::CreateDirectory($Out)
$exe = Join-Path $Out 'AsterPlot.OfflineTests.exe'
$log = Join-Path $Out 'AsterPlot.OfflineTests.log'
& $compiler /nologo /target:exe /platform:anycpu /codepage:65001 /define:TITLECAD_OFFLINE /main:AsterPlot.OfflineTests "/out:$exe" $files
if ($LASTEXITCODE -ne 0) { throw 'Offline test compilation failed.' }
$lines = & $exe
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $log -Encoding UTF8
$lines
if ($code -ne 0) { throw "Offline test failed. See $log" }

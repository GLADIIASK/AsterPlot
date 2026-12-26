#requires -Version 5.1
<#
.SYNOPSIS
Create AsterPlot.cuix with the 2014 AcCui writer and verify it offline.
.EXAMPLE
.\tools\Build-Menu.ps1 -Ac2014 '.\sdk\AutoCAD 2014' -Versions 2014,2021
.DESCRIPTION
Each additional reader runs in its own process. This command never launches
AutoCAD, installs the menu, or copies Autodesk DLLs to the output folder.
AutoCAD 2010 uses the plug-in commands without this optional CUIX.
#>
[CmdletBinding()]
param(
    [ValidateSet('2014','2018','2021','2024')]
    [string[]]$Versions=@('2014'),
    [switch]$All,
    [string]$Ac2014="$env:ProgramFiles\Autodesk\AutoCAD 2014",
    [string]$Ac2018="$env:ProgramFiles\Autodesk\AutoCAD 2018",
    [string]$Ac2021="$env:ProgramFiles\Autodesk\AutoCAD 2021",
    [string]$Ac2024="$env:ProgramFiles\Autodesk\AutoCAD 2024",
    [ValidateNotNullOrEmpty()][string]$Out="$PSScriptRoot\..\build\portable"
)
$ErrorActionPreference='Stop'
if($All){$Versions=@('2014','2018','2021','2024')}
$dest=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
$target=Join-Path $dest 'AsterPlot.cuix'
if(Test-Path -LiteralPath $target){throw "Refusing to replace $target. Specify -Out with a fresh folder."}
$source=Join-Path (Split-Path -Parent $PSScriptRoot) 'src\menu\ClassicMenu.cs'
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$paths=@{'2014'=$Ac2014;'2018'=$Ac2018;'2021'=$Ac2021;'2024'=$Ac2024}
$years=@(@('2014')+$Versions | Select-Object -Unique)
$stage=Join-Path $dest ('.menu-'+[Guid]::NewGuid().ToString('N'))
$cuix=Join-Path $stage 'AsterPlot.cuix'
[void][IO.Directory]::CreateDirectory($stage)
try{
    foreach($year in $years){
        $folder=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($paths[$year])
        $api=Join-Path $folder 'AcCui.dll'
        if(![IO.File]::Exists($api)){throw "Missing $api. Specify -Ac$year with the AutoCAD $year SDK folder."}
        $tool=Join-Path $stage "ClassicMenu-$year.exe"
        & $csc /nologo /target:exe /codepage:65001 /platform:x64 "/r:$api" "/out:$tool" $source
        if($LASTEXITCODE -ne 0){throw "Could not compile the AutoCAD $year menu utility."}
        # The writer also reads the saved menu back before returning.
        $mode=if($year -eq '2014'){'create'}else{'check'}
        & $tool $api $mode $cuix
        if($LASTEXITCODE -ne 0){throw "AutoCAD $year menu validation failed."}
    }
    [IO.File]::Move($cuix,$target)
    "Built $target"
}finally{
    foreach($year in $years){[IO.File]::Delete((Join-Path $stage "ClassicMenu-$year.exe"))}
    [IO.File]::Delete($cuix)
    [IO.Directory]::Delete($stage)
}

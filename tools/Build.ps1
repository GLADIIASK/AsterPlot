#requires -Version 5.1
<#
.SYNOPSIS
Build one or more AsterPlot x64 plug-ins from source on Windows.
.EXAMPLE
.\tools\Build.ps1
.EXAMPLE
.\tools\Build.ps1 -Versions 2018,2021 -Ac2018 '.\sdk\AutoCAD 2018' -Out .\build\local
.EXAMPLE
.\tools\Build.ps1 -All -SkipMenu
.DESCRIPTION
The default target is AutoCAD 2021. Each -AcYEAR parameter names the folder
containing that SDK's managed assemblies. No Autodesk DLLs are redistributed.
Use a fresh output directory for rebuilds. The optional classic menu requires
the 2014 writer. Run Build-Menu.ps1 separately for strict menu validation.
#>
[CmdletBinding()]
param(
    [ValidateSet('2010','2014','2018','2021','2024')]
    [Alias('Version')][string[]]$Versions=@('2021'),
    [switch]$All,
    [string]$Ac2010="$env:ProgramFiles\AutoCAD 2010",
    [string]$Ac2014="$env:ProgramFiles\Autodesk\AutoCAD 2014",
    [string]$Ac2018="$env:ProgramFiles\Autodesk\AutoCAD 2018",
    [string]$Ac2021="$env:ProgramFiles\Autodesk\AutoCAD 2021",
    [string]$Ac2024="$env:ProgramFiles\Autodesk\AutoCAD 2024",
    [ValidateNotNullOrEmpty()][string]$Out="$PSScriptRoot\..\build\portable",
    [switch]$SkipMenu
)
$ErrorActionPreference='Stop'
if($All){$Versions=@('2010','2014','2018','2021','2024')}
$Versions=@($Versions | Select-Object -Unique)
if(!$Versions.Count){throw 'Select at least one AutoCAD target.'}
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$dest=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
$framework="$env:WINDIR\Microsoft.NET\Framework64"
$csc="$framework\v4.0.30319\csc.exe"
if(![IO.File]::Exists($csc)){throw "Install .NET Framework 4.x x64 with the C# compiler. Missing $csc"}
$paths=@{'2010'=$Ac2010;'2014'=$Ac2014;'2018'=$Ac2018;'2021'=$Ac2021;'2024'=$Ac2024}
$series=@{'2010'='18.0';'2014'='19.1';'2018'='22.0';'2021'='24.0';'2024'='24.3'}

# Keep tests, the installer, and the standalone CUIX utility out of the plug-in.
$files=@(
    'BatchPlan.cs','TitleProfiles.cs','TitleForms.cs','TitleCad.cs','TitleCommands.cs',
    'OutputApproval.cs','PdfSaveDialog.cs','FilterPreferences.cs','BatchRules.cs',
    'BatchOptions.cs','BatchOutput.cs','PrintProgress.cs','CadOverlay.cs','CadEntry.cs',
    'CadReviewSession.cs','ScaleHint.cs','Plan.cs','Geometry.cs','Review.cs','ReadFrames.cs',
    'Commands.cs','Plot.cs','merge\Merge.cs'
) | ForEach-Object {
    $file=Join-Path $src $_
    if(![IO.File]::Exists($file)){throw "Missing source file $file"}
    $file
}

function Get-AsterPlotReferences([string]$Year) {
    $folder=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($paths[$Year])
    $modules=@('acdbmgd','acmgd','AdWindows')
    if($Year -ne '2010'){$modules+='accoremgd'}
    foreach($module in $modules){
        $file=Join-Path $folder "$module.dll"
        if(![IO.File]::Exists($file)){throw "Missing $file. Specify -Ac$Year with the AutoCAD $Year SDK folder."}
        if($module -ne 'AdWindows' -or $Year -eq '2010'){
            $expected=if($module -eq 'AdWindows'){'2.1'}else{$series[$Year]}
            $found=[Reflection.AssemblyName]::GetAssemblyName($file).Version.ToString(2)
            if($found -ne $expected){throw "AutoCAD $Year requires $module $expected, found $found in $file"}
        }
        "/r:$file"
    }
    if($Year -eq '2010'){
        # CLR 2.0 host. The newer compiler supplies language syntax only.
        $ref=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies\Microsoft\Framework'
        $assemblies=@('mscorlib','System','System.Drawing','System.Windows.Forms','System.Xml','System.Data') |
            ForEach-Object {"$framework\v2.0.50727\$_.dll"}
        $assemblies+=@('WindowsBase','PresentationCore','PresentationFramework') |
            ForEach-Object {"$ref\v3.0\$_.dll"}
        $assemblies+="$ref\v3.5\System.Core.dll"
        foreach($file in $assemblies){
            if(![IO.File]::Exists($file)){throw "AutoCAD 2010 needs .NET Framework 3.5 and reference assemblies. Missing $file"}
            "/r:$file"
        }
    }else{
        foreach($name in 'WindowsBase','PresentationCore','PresentationFramework'){
            "/r:$framework\v4.0.30319\WPF\$name.dll"
        }
        '/r:System.Xaml.dll'
    }
}

foreach($year in $Versions){
    $target=Join-Path $dest "AsterPlot-$year.dll"
    if(Test-Path -LiteralPath $target){throw "Refusing to replace $target. Specify -Out with a fresh folder."}
}
# Stage under the output folder so File.Move publishes each DLL without
# replacing any file created by another build after the initial check.
$stage=Join-Path $dest ('.asterplot-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($stage)
try{
    foreach($year in $Versions){
        $options=@('/nologo','/target:library','/optimize+','/platform:x64','/codepage:65001',"/define:CAD$year")
        if($year -eq '2010'){$options=@('/noconfig','/nostdlib+')+$options}
        $refs=@(Get-AsterPlotReferences $year)
        $dll=Join-Path $stage "AsterPlot-$year.dll"
        & $csc $options "/out:$dll" $refs $files
        if($LASTEXITCODE -ne 0 -or ![IO.File]::Exists($dll)){throw "Compilation failed for AutoCAD $year."}
    }
    foreach($year in $Versions){
        $name="AsterPlot-$year.dll"
        $target=Join-Path $dest $name
        [IO.File]::Move((Join-Path $stage $name),$target)
        "Built $target"
    }
}finally{
    foreach($year in $Versions){[IO.File]::Delete((Join-Path $stage "AsterPlot-$year.dll"))}
    [IO.Directory]::Delete($stage)
}

$readers=@($Versions | Where-Object {$_ -ne '2010'})
if(!$SkipMenu -and $readers.Count){
    try{
        $writer=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Ac2014)
        if(Test-Path -LiteralPath (Join-Path $dest 'AsterPlot.cuix')){
            Write-Warning 'Keeping the existing AsterPlot.cuix. Use a fresh output folder to generate a new menu.'
        }elseif([IO.File]::Exists((Join-Path $writer 'AcCui.dll'))){
            & "$PSScriptRoot\Build-Menu.ps1" -Versions $readers -Out $dest -Ac2014 $Ac2014 -Ac2018 $Ac2018 -Ac2021 $Ac2021 -Ac2024 $Ac2024
        }else{
            Write-Warning 'Skipped optional classic menu. Supply -Ac2014 with AcCui.dll to generate it.'
        }
    }catch{
        Write-Warning "The plug-in build succeeded. Optional classic menu generation failed. $($_.Exception.Message)"
    }
}

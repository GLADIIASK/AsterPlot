#Requires -Version 5.1
# Create a standalone Windows x64 installer for this checkout. It contains
# only the inventory of this build. Keep the matching installer to uninstall it.
# Packaging does not run the installer, CAD or any payload executable.
[CmdletBinding()]
param(
    [string]$Payload = (Join-Path $PSScriptRoot '..\build\portable'),
    [string]$Out = (Join-Path $PSScriptRoot '..\build\AsterPlot-0.3.2-Local-Setup.exe')
)
$ErrorActionPreference = 'Stop'
$setup = Join-Path $PSScriptRoot '..\src\setup'
$manifest = Join-Path $PSScriptRoot '..\src\menu\PackageContents.xml'
$version = '0.3.2'
$series = [ordered]@{
    '2010'='R18.0'; '2014'='R19.1'; '2018'='R22.0'; '2021'='R24.0'
    '2022'='R24.1'; '2023'='R24.2'; '2024'='R24.3'
}
$years = @($series.Keys)
$required = @(
    'AsterPlot-2010.dll','AsterPlot-2014.dll','AsterPlot-2018.dll',
    'AsterPlot-2021.dll','AsterPlot-2024.dll','AsterPlot.cuix','AsterPlot-Demo.dxf',
    'runtime\python.exe','runtime\python312.dll','runtime\python312.zip','runtime\python312._pth',
    'runtime\DLLs\pyexpat.pyd','runtime\DLLs\unicodedata.pyd','runtime\NOTICE.txt',
    'runtime\licenses\CPython.txt','runtime\licenses\Expat.txt','runtime\licenses\pypdf.txt',
    'runtime\licenses\Unicode.txt','runtime\licenses\zlib.txt'
)
$optional = @('使用说明.txt','SHA256.txt')
if (!(Test-Path -LiteralPath $Payload -PathType Container)) {
    throw "Expected a complete portable directory at '$Payload'. Build all five plug-ins first or specify -Payload."
}
$root = Get-Item -LiteralPath $Payload -Force
$xml = Get-Item -LiteralPath $manifest -Force
if ($xml.PSIsContainer -or (($xml.Attributes -bor $root.Attributes) -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Expected a regular portable directory and PackageContents.xml without links.'
}
$base = $root.FullName.TrimEnd('\') + '\'
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
$folder = [IO.Path]::GetDirectoryName($destination)
if ($destination.StartsWith($base,[StringComparison]::OrdinalIgnoreCase) -or
    [IO.Path]::GetExtension($destination) -ine '.exe' -or (Test-Path -LiteralPath $destination)) {
    throw 'Use -Out to select a new .exe outside the portable directory. Existing files will not be replaced.'
}

# Include only the runtime, its notices, demo, plug-ins, menu and optional documentation.
$files = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
$files.Add('PackageContents.xml',$xml.FullName)
$queue = [Collections.Generic.Queue[string]]::new()
$queue.Enqueue($root.FullName)
while ($queue.Count) {
    foreach ($item in Get-ChildItem -LiteralPath $queue.Dequeue() -Force) {
        $rel = $item.FullName.Substring($base.Length)
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked payload item: $rel" }
        if ($item.PSIsContainer) {
            if ($rel -notin 'runtime','runtime\DLLs','runtime\licenses') { throw "Unexpected payload folder: $rel" }
            $queue.Enqueue($item.FullName)
            continue
        }
        if ($rel -notin $required -and $rel -notin $optional) { throw "Unexpected payload file: $rel" }
        if ($item.Length -eq 0) { throw "Empty payload file: $rel" }
        $files.Add("Contents\$rel",$item.FullName)
    }
}
$missing = @($required | Where-Object { !$files.ContainsKey("Contents\$_") })
if ($missing.Count) {
    throw ("The installer needs all five DLLs (2010, 2014, 2018, 2021, 2024), menu, demo and full runtime. " +
           "Partial builds can be used separately. Missing: " + ($missing -join ', '))
}

# If the portable directory already has a file inventory, require it to agree
# with the exact bytes embedded below. It never determines which files to add.
$digests = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
if ($files.ContainsKey('Contents\SHA256.txt')) {
    foreach ($line in Get-Content -LiteralPath $files['Contents\SHA256.txt'] -Encoding UTF8) {
        if ($line -notmatch '^([a-fA-F0-9]{64})  (.+)$') { throw 'Invalid portable SHA256.txt line.' }
        $name = 'Contents\' + $Matches[2].Replace('/','\')
        if ($name -ieq 'Contents\SHA256.txt' -or !$files.ContainsKey($name)) {
            throw "Unexpected file in portable SHA256.txt: $name"
        }
        $digests.Add($name,$Matches[1])
    }
    if ($digests.Count -ne $files.Count - 2) { throw 'Incomplete portable SHA256.txt.' }
}

# Validate the exact bytes that will be embedded for the all-years selection.
$xmlBytes = [IO.File]::ReadAllBytes($xml.FullName)
$settings = [Xml.XmlReaderSettings]::new()
$settings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
$settings.XmlResolver = $null
$settings.CloseInput = $true
$reader = [Xml.XmlReader]::Create([IO.MemoryStream]::new($xmlBytes),$settings)
try {
    $doc = [Xml.XmlDocument]::new()
    $doc.XmlResolver = $null
    $doc.Load($reader)
} finally { $reader.Dispose() }
$package = $doc.DocumentElement
if ($package.LocalName -cne 'ApplicationPackage' -or $package.GetAttribute('AppVersion') -cne $version -or
    $package.GetAttribute('Name') -cne 'AsterPlot') { throw 'Unexpected package identity or version.' }
$groups = $package.SelectNodes('Components')
if ($groups.Count -ne $years.Count -or $doc.SelectNodes('//ComponentEntry').Count -ne 13) {
    throw 'Expected 7 host entries and 6 menu entries.'
}
for ($i=0; $i -lt $years.Count; $i++) {
    $year = $years[$i]
    $binary = if ($year -in '2022','2023') { '2021' } else { $year }
    $group = $groups[$i]
    $runtime = $group.SelectSingleNode('RuntimeRequirements')
    if ($group.SelectNodes('RuntimeRequirements').Count -ne 1 -or
        $runtime.GetAttribute('OS') -cne 'Win64' -or $runtime.GetAttribute('Platform') -cne 'AutoCAD*' -or
        $runtime.GetAttribute('SeriesMin') -cne $series[$year] -or $runtime.GetAttribute('SeriesMax') -cne $series[$year]) {
        throw "Unexpected AutoCAD series or platform for $year."
    }
    $entries = $group.SelectNodes('ComponentEntry')
    $hasMenu = $year -ne '2010'
    if ($entries.Count -ne (1 + [int]$hasMenu) -or
        ($hasMenu -and ($entries[0].HasAttribute('AppName') -or
                         $entries[0].GetAttribute('ModuleName') -cne './Contents/AsterPlot.cuix'))) {
        throw "Unexpected AutoCAD menu mapping for $year."
    }
    $entry = $entries[$entries.Count - 1]
    if ($entry.GetAttribute('AppName') -cne "AsterPlot-$year" -or
        $entry.GetAttribute('ModuleName') -cne "./Contents/AsterPlot-$binary.dll") {
        throw "Incorrect DLL for AutoCAD $year."
    }
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $csc -PathType Leaf)) { throw 'Windows x64 .NET Framework 4.x compiler required.' }
[void][IO.Directory]::CreateDirectory($folder)
$stage = Join-Path $folder ('pack-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($stage)
$owned = [Collections.Generic.List[string]]::new()
try {
    # Embed one immutable manifest per nonempty combination. The complete
    # manifest occupies the PackageContents.xml slot in the payload index.
    $all = (1 -shl $years.Count) - 1
    foreach ($mask in 1..($all - 1)) {
        $copy = $doc.CloneNode($true)
        $nodes = @($copy.SelectNodes('/ApplicationPackage/Components'))
        $choices = @(for ($i=0; $i -lt $years.Count; $i++) {
            if ($mask -band (1 -shl $i)) { $years[$i] }
            else { [void]$nodes[$i].ParentNode.RemoveChild($nodes[$i]) }
        })
        $id = $choices -join '+'
        $remaining = @($copy.SelectNodes('//ComponentEntry[@AppName]') | ForEach-Object {
            $_.GetAttribute('AppName') -replace '^AsterPlot-',''
        })
        if (($remaining -join '+') -cne $id) { throw "Incorrect activation manifest $id." }
        $variant = Join-Path $stage "$id.xml"
        $owned.Add($variant)
        $copy.Save($variant)
        $files.Add("Manifest@$id",$variant)
    }
    $options = [Collections.Generic.List[string]]::new()
    $index = [Collections.Generic.List[string]]::new()
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        foreach ($name in ($files.Keys | Sort-Object)) {
            if ($name -eq 'PackageContents.xml') { $data = $xmlBytes }
            else { $data = [IO.File]::ReadAllBytes($files[$name]) }
            $hash = [BitConverter]::ToString($sha.ComputeHash($data)).Replace('-','')
            if ($digests.ContainsKey($name) -and $digests[$name] -ine $hash) { throw "Portable SHA256.txt mismatch: $name" }
            $key = 'AP' + $index.Count
            $part = Join-Path $stage ($key + '.gz')
            $output = [IO.File]::Open($part,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
            $owned.Add($part)
            try {
                $gzip = [IO.Compression.GZipStream]::new($output,[IO.Compression.CompressionMode]::Compress)
                try { $gzip.Write($data,0,$data.Length) } finally { $gzip.Dispose() }
            } finally { $output.Dispose() }
            $index.Add($hash + [char]9 + $data.Length + [char]9 + $name)
            $options.Add('/resource:"' + $part + '",' + $key)
        }
    } finally { $sha.Dispose() }
    $listing = Join-Path $stage 'payload.txt'
    $owned.Add($listing)
    [IO.File]::WriteAllLines($listing,$index.ToArray(),[Text.Encoding]::UTF8)
    $options.Add('/resource:"' + $listing + '",AsterPlotIndex')
    $argsFile = Join-Path $stage 'build.rsp'
    $owned.Add($argsFile)
    [IO.File]::WriteAllLines($argsFile,$options.ToArray(),[Text.Encoding]::UTF8)
    $exe = Join-Path $stage 'Setup.exe'
    $owned.Add($exe)
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /warnaserror+ /codepage:65001 "/win32manifest:$setup\Setup.manifest" "/out:$exe" "@$argsFile" "$setup\Bundle.cs" "$setup\Setup.cs"
    if ($LASTEXITCODE -ne 0 -or ![IO.File]::Exists($exe)) { throw 'C# installer compilation failed.' }
    if ([Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString() -cne "$version.0") {
        throw 'Compiled Setup version does not match PackageContents.xml.'
    }
    [IO.File]::Move($exe,$destination)
    "Built $destination ($($index.Count - $all + 1) installed files, $all activation choices)."
    'Local build only. Use the matching installer to remove any existing AsterPlot installation before switching builds.'
} finally {
    foreach ($part in $owned) { if ([IO.File]::Exists($part)) { [IO.File]::Delete($part) } }
    [IO.Directory]::Delete($stage,$false)
}

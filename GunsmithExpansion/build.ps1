<#
.SYNOPSIS
    Compiles GunsmithExpansion.dll against the installed game's assemblies and installs the mod
    (manifest.xml, DLL, Textures\, Books\ and Data\f5-snapshot-fields.json) into <GameDir>\Mods\GunsmithExpansion.

.DESCRIPTION
    Uses the C# compiler (csc.dll) of the newest .NET SDK found through `dotnet --list-sdks`.
    No NuGet packages are restored: the build references mscorlib, Harmony and the game code
    from <GameDir>\Probably Stolen_Data\Managed. Close the game before installing over a copy
    the game has loaded.

    Data\f5-snapshot-fields.json is the field table of the installed DLL for F5 Quick Save Plus
    (src\F5SnapshotSpec.cs), written by ..\F5SnapshotSave\tools\generate_spec_fields.ps1.

.PARAMETER GameDir
    Game installation directory.

.PARAMETER OutDir
    Folder that receives manifest.xml, the DLL, Textures\, Books\ and the field table. Defaults to <GameDir>\Mods\GunsmithExpansion.
#>
param(
    [string]$GameDir = 'E:\SteamLibrary\steamapps\common\Probably Stolen',
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'
$modName = 'GunsmithExpansion'
$assemblyName = 'VVittgenstein.GunsmithExpansion'

$managed = Join-Path $GameDir 'Probably Stolen_Data\Managed'
if (-not (Test-Path -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll'))) {
    throw "Assembly-CSharp.dll not found under '$managed'. Pass -GameDir."
}
if (-not $OutDir) { $OutDir = Join-Path $GameDir "Mods\$modName" }

$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdkLine = & $dotnet --list-sdks | Select-Object -Last 1
if ($sdkLine -notmatch '^(\S+) \[(.+)\]$') { throw "Unexpected 'dotnet --list-sdks' output: $sdkLine" }
$csc = Join-Path (Join-Path $Matches[2] $Matches[1]) 'Roslyn\bincore\csc.dll'
if (-not (Test-Path -LiteralPath $csc)) { throw "csc.dll not found at '$csc'." }
# Field table for F5 Quick Save Plus (src\F5SnapshotSpec.cs), written from the built DLL. Checked before anything is
# built, so that a checkout without the tool fails before it writes to -OutDir.
$specTool = Join-Path $PSScriptRoot '..\F5SnapshotSave\tools\generate_spec_fields.ps1'
if (-not (Test-Path -LiteralPath $specTool)) { throw "generate_spec_fields.ps1 not found at '$specTool'." }

$staging = Join-Path ([System.IO.Path]::GetTempPath()) ("$modName-build-" + [System.Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    # Mono unifies weak-named assemblies by their embedded name. Other Workshop
    # mods also ship GunsmithExpansion.dll; retain the package filename while
    # compiling a unique assembly identity.
    $dll = Join-Path $staging "$assemblyName.dll"
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($opt in '-nologo', '-nostdlib+', '-target:library', '-langversion:7.3',
                     '-optimize+', '-deterministic+', '-debug-') { $lines.Add($opt) }
    $lines.Add("-out:`"$dll`"")
    Get-ChildItem -LiteralPath $managed -Filter '*.dll' | Sort-Object Name | ForEach-Object { $lines.Add("-r:`"$($_.FullName)`"") }
    Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $lines.Add("`"$($_.FullName)`"") }
    $rsp = Join-Path $staging 'csc.rsp'
    [System.IO.File]::WriteAllLines($rsp, $lines, (New-Object System.Text.UTF8Encoding($false)))

    & $dotnet $csc -noconfig "@$rsp"
    if ($LASTEXITCODE -ne 0) { throw "csc exited with code $LASTEXITCODE." }

    # The field table is made from the DLL just built, in the staging folder, before anything is copied: F5 Quick Save
    # Plus uses it only when the module version id recorded in it equals the one of the DLL the game loads. When
    # compiling or making the table fails, nothing is copied to -OutDir. The tool takes the assembly name from the DLL,
    # so the table is keyed by $assemblyName, the name the game loads it under.
    $stagedTable = Join-Path $staging 'Data\f5-snapshot-fields.json'
    & $specTool -Dll $dll -Out $stagedTable -GameDir $GameDir
    if (-not (Test-Path -LiteralPath $stagedTable)) { throw "The field table was not written: $stagedTable" }

    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    Copy-Item -LiteralPath $dll -Destination (Join-Path $OutDir "$modName.dll") -Force
    New-Item -ItemType Directory -Force -Path (Join-Path $OutDir 'Data') | Out-Null
    Copy-Item -LiteralPath $stagedTable -Destination (Join-Path $OutDir 'Data\f5-snapshot-fields.json') -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'manifest.xml') -Destination (Join-Path $OutDir 'manifest.xml') -Force
    # Textures\Items\*.png: item pictures the game's ModLoader loads into this mod's sprites (the guns and gun mods).
    # T-073 keeps the original review inputs on disk to verify earlier layouts.
    # Neither the two unused cards nor their mounted views ship in this version.
    $reviewOnly = 'gse_a056.png', 'gse_a078.png', 'gse_a056_view_*.png', 'gse_a078_view_*.png'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Textures') -Destination $OutDir -Recurse -Force -Exclude $reviewOnly
    # Books\*.json: the in-game manuals (src\Manual.cs), which the game's paper book registry reads from the top level of Books\ at start-up.
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Books') -Destination $OutDir -Recurse -Force
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $OutDir "$modName.dll")).Hash
    Write-Host "Installed $modName to $OutDir"
    Write-Host "SHA256 $modName.dll: $hash"
}
finally {
    if (Test-Path -LiteralPath $staging) {
        $resolvedStaging = (Resolve-Path -LiteralPath $staging).Path
        $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
        if (!$resolvedStaging.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -or
            (Split-Path -Leaf $resolvedStaging) -notmatch ('^' + [regex]::Escape($modName) + '-build-[0-9a-f]{32}$') -or
            ((Get-Item -LiteralPath $resolvedStaging).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected build cleanup path' }
        Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
    }
}

<#
.SYNOPSIS
    Builds the seven mods into a separate output directory.
.PARAMETER GameDir
    Probably Stolen installation containing Probably Stolen_Data\Managed.
.PARAMETER OutDir
    Empty output directory. Defaults to a new directory under the system temporary directory.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [string]$OutDir = (Join-Path ([IO.Path]::GetTempPath()) ('ProbablyStolenMods-' + [Guid]::NewGuid().ToString('N')))
)

$ErrorActionPreference = 'Stop'
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
$managed = Join-Path $GameDir 'Probably Stolen_Data\Managed'
foreach ($file in 'Assembly-CSharp.dll', 'Unity.Burst.Cecil.dll') {
    if (-not (Test-Path -LiteralPath (Join-Path $managed $file) -PathType Leaf)) {
        throw "Missing $file under '$managed'."
    }
}
$OutDir = [IO.Path]::GetFullPath($OutDir)
if (Test-Path -LiteralPath $OutDir) {
    if (-not (Test-Path -LiteralPath $OutDir -PathType Container) -or
        @(Get-ChildItem -LiteralPath $OutDir -Force).Count -ne 0) {
        throw "Output directory must be empty: $OutDir"
    }
}
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

# F5ForceSave writes the snapshot field table of the game and its own DLL. Gunsmith Expansion, Moneylending
# and KeptShotgun follow the snapshot compatibility spec (F5SnapshotSave/spec): each build writes the field
# table of its own DLL (Data\f5-snapshot-fields.json).
$mods = @('F5ForceSave', 'F5SnapshotSave', 'MentorNoteAutoFile', 'KeptShotgun', 'Moneylending',
          'GunsmithExpansion', 'GunsmithExpansion2077')
foreach ($mod in $mods) {
    & (Join-Path $PSScriptRoot "$mod\build.ps1") -GameDir $GameDir -OutDir (Join-Path $OutDir $mod)
}

Write-Host "All seven mods built: $OutDir"
Write-Host 'To install, close the game and copy the required mod folders into its Mods directory.'

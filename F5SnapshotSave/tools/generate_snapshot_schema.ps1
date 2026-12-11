# Generate names/flags from the installed SDK at build time. The mod uses ModReflect for runtime access.
param(
    [string]$GameDir = 'E:\SteamLibrary\steamapps\common\Probably Stolen',
    [string]$Out = (Join-Path $PSScriptRoot '..\Data\snapshot-schema.json'),
    [string[]]$ModAssemblies = @(),
    [string]$SnapshotDll = (Join-Path $GameDir 'Mods\F5SnapshotSave\F5SnapshotSave.dll')
)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameDir 'Probably Stolen_Data\Managed'
Add-Type -Path (Join-Path $managed 'Unity.Burst.Cecil.dll')
# The schema excludes CorpPresence starting with 0.8.0 (T-029 plan section 14, 2026-11-12).
# Older build scripts pass all integration DLLs. Only the Plus DLL contributes mod fields.
if ($ModAssemblies.Count -gt 0) {
    $self = @($ModAssemblies | Where-Object { [IO.Path]::GetFileName($_) -ieq 'F5SnapshotSave.dll' })
    if ($self.Count -gt 1) { throw 'Multiple Plus assemblies provided' }
    if ($self.Count -eq 1) {
        if ($PSBoundParameters.ContainsKey('SnapshotDll') -and [IO.Path]::GetFullPath($SnapshotDll) -ine [IO.Path]::GetFullPath($self[0])) {
            throw 'Two different Plus assemblies provided'
        }
        $SnapshotDll = $self[0]
    }
}
$files = @((Join-Path $managed 'Assembly-CSharp.dll'), $SnapshotDll)
$modules = [ordered]@{}
$fields = [ordered]@{}
foreach ($file in $files) {
    $module = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path -LiteralPath $file).Path)
    try {
        $name = $module.Assembly.Name.Name
        if ($name -notin @('Assembly-CSharp','F5SnapshotSave') -or $modules.Contains($name)) {
            throw "Unexpected input assembly: $file ($name)"
        }
        $modules[$name] = $module.Mvid.ToString('N')
        foreach ($type in $module.GetTypes()) {
            if ($type.Name -eq '<Module>') { continue }
            $key = $name + ':' + $type.FullName.Replace('/', '+')
            $rows = @(foreach ($field in $type.Fields) {
                if ($field.IsLiteral) { continue }
                [ordered]@{ Name=$field.Name; Static=$field.IsStatic; ReadOnly=$field.IsInitOnly; ValueType=$field.FieldType.IsValueType; FieldType=$field.FieldType.FullName.Replace('/', '+') }
            })
            $fields[$key] = $rows
        }
    }
    finally { $module.Dispose() }
}
$document = [ordered]@{ Format=2; Modules=$modules; Fields=$fields }
$parent = Split-Path -Parent ([IO.Path]::GetFullPath($Out))
New-Item -ItemType Directory -Path $parent -Force | Out-Null
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Out), ($document | ConvertTo-Json -Depth 8 -Compress), [Text.UTF8Encoding]::new($false))
"Schema: $($fields.Count) types in $($modules.Count) assemblies; $Out"

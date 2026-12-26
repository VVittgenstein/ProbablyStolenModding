# Generate names/flags from the installed SDK at build time. The mod uses ModReflect for runtime access.
param(
    [string]$GameDir = 'E:\SteamLibrary\steamapps\common\Probably Stolen',
    [Parameter(Mandatory=$true)][string]$Out,
    [Parameter(Mandatory=$true)][string]$SnapshotDll
)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameDir 'Probably Stolen_Data\Managed'
Add-Type -Path (Join-Path $managed 'Unity.Burst.Cecil.dll')
$files = @((Join-Path $managed 'Assembly-CSharp.dll'), $SnapshotDll)
$modules = [ordered]@{}
$fields = [ordered]@{}
$callbacks = [Collections.Generic.List[string]]::new()
foreach ($file in $files) {
    $module = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path -LiteralPath $file).Path)
    try {
        $name = $module.Assembly.Name.Name
        if ($name -notin @('Assembly-CSharp','F5ForceSave') -or $modules.Contains($name)) {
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
            # The 1.0.1.5 game assigned different ordinals to the same client callbacks.
            if ($name -eq 'Assembly-CSharp' -and $type.FullName -cmatch '^StoreClient(?:UniqueList|Manager|ListSupplier|List)?(?:/|$)') {
                foreach ($method in $type.Methods) {
                    if ($method.Name -cmatch '>b__') {
                        $callbacks.Add($type.FullName.Replace('/', '+') + ':' + $method.Name)
                    }
                }
            }
        }
    }
    finally { $module.Dispose() }
}
$document = [ordered]@{ Format=2; Modules=$modules; Fields=$fields; ClientCallbacks=$callbacks }
$parent = Split-Path -Parent ([IO.Path]::GetFullPath($Out))
New-Item -ItemType Directory -Path $parent -Force | Out-Null
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Out), ($document | ConvertTo-Json -Depth 8 -Compress), [Text.UTF8Encoding]::new($false))
"Schema: $($fields.Count) types in $($modules.Count) assemblies; $Out"

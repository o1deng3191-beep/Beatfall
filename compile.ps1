param(
    [Parameter(Mandatory=$true)][string]$ManagedDir,
    [Parameter(Mandatory=$true)][string]$CompilerPath
)
$ErrorActionPreference = 'Stop'
$ManagedDir = (Resolve-Path -LiteralPath $ManagedDir).Path
$CompilerPath = (Resolve-Path -LiteralPath $CompilerPath).Path
Push-Location $PSScriptRoot
try {
    $output = Join-Path $PSScriptRoot 'build'
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    $baker = Join-Path $output 'Bake.exe'
    $names = @('mscorlib','System','System.Core','netstandard','UnityModManager/UnityModManager','UnityModManager/0Harmony','Assembly-CSharp','RDTools','UnityEngine.CoreModule','UnityEngine.TextRenderingModule','UnityEngine.IMGUIModule','UnityEngine.InputLegacyModule','UnityEngine.JSONSerializeModule','UnityEngine.ImageConversionModule')
    $refs = @($names | ForEach-Object {
        $ref = Join-Path $ManagedDir "$_.dll"
        if (-not (Test-Path -LiteralPath $ref -PathType Leaf)) { throw "Missing assembly: $ref" }
        "/r:$ref"
    })
    & $CompilerPath /nologo /optimize+ /r:System.Drawing.dll "/out:$baker" art/Bake.cs
    if ($LASTEXITCODE -ne 0) { throw "Mask compiler failed: $LASTEXITCODE" }
    & $baker
    if ($LASTEXITCODE -ne 0) { throw "Mask bake failed: $LASTEXITCODE" }
    $files = @(Get-ChildItem -LiteralPath src -Filter *.cs -Recurse | ForEach-Object FullName)
    $dll = Join-Path $output 'LaneReaderV2.dll'
    & $CompilerPath /nostdlib /nologo /optimize+ /target:library /resource:Legacy260.bin,Beatfall260 /resource:art/feibai.mask,Beatfall.feibai /resource:art/drop.mask,Beatfall.drop "/out:$dll" $refs $files
    if ($LASTEXITCODE -ne 0) { throw "Mod compiler failed: $LASTEXITCODE" }
    Write-Output "Built $dll"
} finally {
    Pop-Location
}

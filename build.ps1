param(
    [switch]$SelfContained,
    [string]$Output = "dist"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSCommandPath
$project = Join-Path $root "src\FoxholePreview\FoxholePreview.csproj"
$outDir = Join-Path $root $Output

Write-Host "Publishing Foxhole Preview to $outDir"
Write-Host "Self-contained: $($SelfContained.IsPresent)"

dotnet publish $project `
    -c Release `
    -r win-x64 `
    --self-contained:$($SelfContained.IsPresent) `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $outDir

if ($LASTEXITCODE -ne 0) {
    throw "publish failed with exit code $LASTEXITCODE"
}

# Apache-2.0 requires shipping a copy of the license; also keep README next to the exe
foreach ($extra in @("LICENSE", "README.md")) {
    $src = Join-Path $root $extra
    if (Test-Path $src) { Copy-Item $src $outDir -Force }
}

Write-Host "Done: $outDir\FoxholePreview.exe" -ForegroundColor Green


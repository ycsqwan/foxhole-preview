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

Write-Host "Done: $outDir\FoxholePreview.exe" -ForegroundColor Green


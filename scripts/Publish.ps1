param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$Output = "publish\win-x64"
)

$ErrorActionPreference = "Stop"

Write-Host "Running automated tests..." -ForegroundColor Cyan
dotnet test "QuizSys.Tests\QuizSys.Tests.csproj" -c $Configuration
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$projectRoot = [System.IO.Path]::GetFullPath((Get-Location).Path).TrimEnd([char[]]@('\', '/'))
if ([System.IO.Path]::IsPathRooted($Output)) {
    $outputPath = [System.IO.Path]::GetFullPath($Output)
}
else {
    $outputPath = [System.IO.Path]::GetFullPath((Join-Path $projectRoot $Output))
}
$volumeRoot = [System.IO.Path]::GetPathRoot($outputPath)
if (-not [string]::IsNullOrEmpty($volumeRoot)) {
    $volumeRoot = $volumeRoot.TrimEnd([char[]]@('\', '/'))
}
$outputPath = $outputPath.TrimEnd([char[]]@('\', '/'))
$isProjectRootOrParent =
    $projectRoot.Equals($outputPath, [StringComparison]::OrdinalIgnoreCase) -or
    $projectRoot.StartsWith($outputPath + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)

if ([string]::IsNullOrWhiteSpace($outputPath) -or $outputPath -eq $volumeRoot -or $isProjectRootOrParent) {
    throw "拒絕清空不安全的發佈路徑：$outputPath"
}

if (Test-Path -LiteralPath $outputPath) {
    Write-Host "Cleaning old publish output: $outputPath" -ForegroundColor Cyan
    Remove-Item -LiteralPath $outputPath -Recurse -Force
}
else {
    Write-Host "Publish output folder is already clean: $outputPath" -ForegroundColor Cyan
}

Write-Host "Publishing self-contained single-file build..." -ForegroundColor Cyan
dotnet publish "quiz_sys\quiz_sys.csproj" `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $outputPath

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$zipPath = "publish\ExamFlow-$Runtime.zip"
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Compress-Archive -Path (Join-Path $outputPath "*") -DestinationPath $zipPath
$exe = Get-ChildItem -Path $outputPath -Filter "ExamFlow.exe" | Select-Object -First 1

Write-Host ""
Write-Host "Publish complete." -ForegroundColor Green
if ($exe) {
    Write-Host ("EXE : " + $exe.FullName)
    Write-Host ("Size: " + [math]::Round($exe.Length / 1MB, 1) + " MB")
}
Write-Host ("ZIP : " + (Resolve-Path $zipPath))

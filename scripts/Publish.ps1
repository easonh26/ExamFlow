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
    -o $Output

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$zipPath = "publish\ExamFlow-$Runtime.zip"
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Compress-Archive -Path (Join-Path $Output "*") -DestinationPath $zipPath
$exe = Get-ChildItem -Path $Output -Filter "ExamFlow.exe" | Select-Object -First 1

Write-Host ""
Write-Host "Publish complete." -ForegroundColor Green
if ($exe) {
    Write-Host ("EXE : " + $exe.FullName)
    Write-Host ("Size: " + [math]::Round($exe.Length / 1MB, 1) + " MB")
}
Write-Host ("ZIP : " + (Resolve-Path $zipPath))

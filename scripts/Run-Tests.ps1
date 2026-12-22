param(
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"

Write-Host "Restore..." -ForegroundColor Cyan
dotnet restore "quiz_sys.slnx"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Build (warnings as errors)..." -ForegroundColor Cyan
dotnet build "quiz_sys.slnx" -c $Configuration -warnaserror
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Tests..." -ForegroundColor Cyan
dotnet test "QuizSys.Tests\QuizSys.Tests.csproj" -c $Configuration --collect:"XPlat Code Coverage"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Format check..." -ForegroundColor Cyan
dotnet format "quiz_sys.slnx" --verify-no-changes
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Vulnerable package check..." -ForegroundColor Cyan
dotnet list "quiz_sys.slnx" package --vulnerable --include-transitive
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ""
Write-Host "All automated checks passed." -ForegroundColor Green

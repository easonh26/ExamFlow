param(
    [string]$ExePath = "quiz_sys\bin\Debug\net10.0-windows\ExamFlow.exe",
    [int]$Port = 18081,
    [int]$StartupSeconds = 30
)

$ErrorActionPreference = "Stop"

function Check {
    param([string]$Name, [bool]$Condition, [string]$Detail = "")
    if ($Condition) {
        Write-Host "[PASS] $Name" -ForegroundColor Green
    }
    else {
        Write-Host "[FAIL] $Name $Detail" -ForegroundColor Red
        throw "Smoke test failed: $Name"
    }
}

$exe = (Resolve-Path $ExePath).Path
# Settings stay in the legacy QuizSys folder after the ExamFlow rename.
$appData = Join-Path $env:LOCALAPPDATA "QuizSys"
$settingsPath = Join-Path $appData "settings.json"
$backupPath = Join-Path ([System.IO.Path]::GetTempPath()) ("ExamFlow-settings-backup-" + [Guid]::NewGuid().ToString("N") + ".json")
$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("ExamFlow-WPF-Smoke-" + [Guid]::NewGuid().ToString("N"))
$shared = Join-Path $testRoot "shared"
$uploads = Join-Path $testRoot "uploads"
$hadSettings = Test-Path $settingsPath

New-Item -ItemType Directory -Force -Path $appData | Out-Null
New-Item -ItemType Directory -Force -Path $shared | Out-Null
New-Item -ItemType Directory -Force -Path $uploads | Out-Null
[System.IO.File]::WriteAllText((Join-Path $shared "WPF-Smoke-期中考試題.pdf"), "%PDF-1.4 wpf smoke", (New-Object System.Text.UTF8Encoding($false)))

if ($hadSettings) {
    Copy-Item $settingsPath $backupPath -Force
}

$fields = @(
    @{ key = "name"; enabled = $true; required = $true },
    @{ key = "studentId"; enabled = $false; required = $false },
    @{ key = "seatNo"; enabled = $false; required = $false },
    @{ key = "department"; enabled = $false; required = $false },
    @{ key = "className"; enabled = $false; required = $false }
)

$settings = @{
    sharedFolder = $shared
    uploadFolder = $uploads
    port = $Port
    maxUploadMB = 100
    autoStartServer = $true
    preventSleep = $false
    examSetup = @{
        defaultLanguage = "zh-Hant"
        theme = @{ preset = "ocean"; primaryColor = "" }
        zhHant = @{
            brandName = "WPF Smoke"
            logoMark = "W"
            eyebrow = ""
            title = "WPF Smoke 測試"
            subtitle = "自動啟動與服務檢查"
            noticeTitle = "公告"
            notice = "這是由 Wpf-Smoke.ps1 建立的測試設定。"
            footer = "{brand}"
        }
        en = @{}
        upload = @{ openOnStart = $true; allowMultipleFiles = $false; maxFilesPerSubmission = 5 }
        fields = $fields
        fileNameRule = @{ enabled = $false; template = "" }
    }
} | ConvertTo-Json -Depth 10

Set-Content -Path $settingsPath -Value $settings -Encoding UTF8

$process = $null
try {
    Write-Host "Starting $exe" -ForegroundColor Cyan
    $process = Start-Process -FilePath $exe -PassThru
    $baseUrl = "http://127.0.0.1:$Port"
    $deadline = (Get-Date).AddSeconds($StartupSeconds)
    $healthy = $false

    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) {
            break
        }

        try {
            $health = (Invoke-WebRequest -Uri "$baseUrl/health" -UseBasicParsing -TimeoutSec 2).Content
            if ($health -eq "OK") {
                $healthy = $true
                break
            }
        }
        catch {
            Start-Sleep -Milliseconds 500
        }
    }

    Check -Name "WPF app auto-started HTTP server" -Condition $healthy -Detail "processExited=$($process.HasExited)"

    $homeResponse = Invoke-WebRequest -Uri "$baseUrl/" -UseBasicParsing
    Check -Name "WPF app serves custom home title" -Condition ($homeResponse.Content.Contains("WPF Smoke 測試"))
    Check -Name "WPF app serves custom brand" -Condition ($homeResponse.Content.Contains("WPF Smoke"))
    Check -Name "WPF home hides legacy wording" -Condition (-not $homeResponse.Content.Contains("內網") -and -not $homeResponse.Content.Contains("分發") -and -not $homeResponse.Content.Contains("QuizSys") -and -not $homeResponse.Content.Contains("ExamFlow"))
    Check -Name "WPF home has upload call-to-action" -Condition ($homeResponse.Content.Contains('class="upload-cta"'))

    $theme = Invoke-WebRequest -Uri "$baseUrl/assets/theme.css" -UseBasicParsing
    Check -Name "WPF app serves generated theme" -Condition ($theme.Content.Contains("--primary:"))

    $list = Invoke-RestMethod -Uri "$baseUrl/api/files" -UseBasicParsing
    $files = @($list.files)
    Check -Name "WPF app serves shared file list" -Condition ($files.Count -eq 1)
    Check -Name "WPF app sees Chinese file name" -Condition ($files[0].name -eq "WPF-Smoke-期中考試題.pdf")

    $uploadPage = Invoke-WebRequest -Uri "$baseUrl/upload" -UseBasicParsing
    Check -Name "WPF app serves upload page" -Condition ($uploadPage.Content.Contains('id="field-name"'))
    Check -Name "WPF upload page hides disabled fields" -Condition (-not $uploadPage.Content.Contains('id="field-seatNo"'))
    Check -Name "WPF upload page hides legacy wording" -Condition (-not $uploadPage.Content.Contains("內網") -and -not $uploadPage.Content.Contains("分發") -and -not $uploadPage.Content.Contains("ExamFlow"))

    $enPage = Invoke-WebRequest -Uri "$baseUrl/upload?lang=en" -UseBasicParsing
    Check -Name "WPF app serves English upload page" -Condition ($enPage.Content.Contains("Submit answers") -and $enPage.Content.Contains("Name"))

    Check -Name "WPF process is alive after requests" -Condition (-not $process.HasExited)

    Write-Host ""
    Write-Host "WPF smoke test passed." -ForegroundColor Green
}
finally {
    if ($process -and -not $process.HasExited) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        $process.WaitForExit(5000) | Out-Null
    }

    if ($hadSettings) {
        Copy-Item $backupPath $settingsPath -Force
        Remove-Item $backupPath -Force -ErrorAction SilentlyContinue
    }
    else {
        Remove-Item $settingsPath -Force -ErrorAction SilentlyContinue
    }

    Remove-Item $testRoot -Recurse -Force -ErrorAction SilentlyContinue
}

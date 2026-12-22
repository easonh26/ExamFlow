param(
    [string]$BaseUrl = "http://127.0.0.1:8080",
    [string]$SharedRoot = "",
    [string]$UploadRoot = ""
)

$ErrorActionPreference = "Stop"
$failures = New-Object System.Collections.Generic.List[string]
$curlExe = if (Get-Command curl.exe -ErrorAction SilentlyContinue) { "curl.exe" } else { "curl" }
$nullSink = if ([System.IO.Path]::DirectorySeparatorChar -eq '\') { "NUL" } else { "/dev/null" }

function Check {
    param(
        [string]$Name,
        [bool]$Condition,
        [string]$Detail = ""
    )

    if ($Condition) {
        Write-Host "[PASS] $Name" -ForegroundColor Green
    }
    else {
        Write-Host "[FAIL] $Name $Detail" -ForegroundColor Red
        $failures.Add($Name)
    }
}

function Get-StatusCode {
    param([string]$Url)

    $output = & $curlExe -s -o $nullSink -w "%{http_code}" $Url
    return [int]$output
}

Write-Host "ExamFlow smoke test: $BaseUrl" -ForegroundColor Cyan

# 1. Health
try {
    $health = (Invoke-WebRequest -Uri "$BaseUrl/health" -UseBasicParsing).Content
    Check -Name "health endpoint" -Condition ($health -eq "OK")
}
catch {
    Check -Name "health endpoint" -Condition $false -Detail $_.Exception.Message
}

# 2. Home page and security headers
try {
    $homeResponse = Invoke-WebRequest -Uri "$BaseUrl/" -UseBasicParsing
    Check -Name "home returns 200" -Condition ($homeResponse.StatusCode -eq 200)
    Check -Name "home renders portal shell" -Condition ($homeResponse.Content.Contains('id="file-list"') -and $homeResponse.Content.Contains('<html lang='))
    Check -Name "home loads generated theme" -Condition ($homeResponse.Content.Contains('/assets/theme.css'))
    Check -Name "X-Content-Type-Options" -Condition (@($homeResponse.Headers["X-Content-Type-Options"]) -contains "nosniff")
    Check -Name "Content-Security-Policy" -Condition ($null -ne $homeResponse.Headers["Content-Security-Policy"])

    $theme = Invoke-WebRequest -Uri "$BaseUrl/assets/theme.css" -UseBasicParsing
    Check -Name "theme css is generated" -Condition ($theme.StatusCode -eq 200 -and $theme.Content.Contains('--primary:'))
}
catch {
    Check -Name "home page" -Condition $false -Detail $_.Exception.Message
}

# 3. File list and download
try {
    $list = Invoke-RestMethod -Uri "$BaseUrl/api/files" -UseBasicParsing
    $files = @($list.files)
    Check -Name "file list has no error" -Condition ($null -eq $list.error) -Detail $list.error
    Check -Name "file list is not empty" -Condition ($files.Count -gt 0)

    if ($files.Count -gt 0) {
        $first = $files[0]
        $downloadPath = Join-Path ([System.IO.Path]::GetTempPath()) ("quizsys-" + [Guid]::NewGuid().ToString("N") + ".bin")
        Invoke-WebRequest -Uri "$BaseUrl/download/$([Uri]::EscapeDataString($first.id))" -OutFile $downloadPath -UseBasicParsing
        Check -Name "download returns bytes" -Condition ((Get-Item $downloadPath).Length -eq [long]$first.sizeBytes)

        if ($SharedRoot -and (Test-Path $SharedRoot)) {
            $sourcePath = Join-Path $SharedRoot $first.relativePath
            if (Test-Path $sourcePath) {
                $sourceHash = (Get-FileHash $sourcePath -Algorithm SHA256).Hash
                $downloadHash = (Get-FileHash $downloadPath -Algorithm SHA256).Hash
                Check -Name "download SHA256 matches source" -Condition ($sourceHash -eq $downloadHash)
            }
        }

        Remove-Item $downloadPath -Force -ErrorAction SilentlyContinue
    }
}
catch {
    Check -Name "file list / download" -Condition $false -Detail $_.Exception.Message
}

# 4. Upload with token
try {
    $uploadPage = Invoke-WebRequest -Uri "$BaseUrl/upload" -UseBasicParsing
    $tokenMatch = [regex]::Match($uploadPage.Content, 'name="token" value="([^"]+)"')
    Check -Name "upload page has token" -Condition $tokenMatch.Success
    Check -Name "upload page renders locale script" -Condition ($uploadPage.Content.Contains('/assets/i18n.js') -and $uploadPage.Content.Contains('id="upload-form"'))

    if ($tokenMatch.Success) {
        $tempFile = Join-Path ([System.IO.Path]::GetTempPath()) "ExamFlow-Smoke-答案.pdf"
        [System.IO.File]::WriteAllText($tempFile, "%PDF-1.4 smoke test", (New-Object System.Text.UTF8Encoding($false)))

        $response = & $curlExe -s -X POST `
            -F "token=$($tokenMatch.Groups[1].Value)" `
            -F "name=SmokeTest" `
            -F "file=@$tempFile" `
            "$BaseUrl/api/upload"
        $uploadResult = $response | ConvertFrom-Json
        Check -Name "upload succeeds" -Condition ($uploadResult.ok -eq $true) -Detail $response

        if ($UploadRoot -and (Test-Path $UploadRoot) -and $uploadResult.ok) {
            $savedPath = Join-Path $UploadRoot $uploadResult.fileName
            Check -Name "uploaded file exists" -Condition (Test-Path $savedPath)
            if (Test-Path $savedPath) {
                $sourceHash = (Get-FileHash $tempFile -Algorithm SHA256).Hash
                $savedHash = (Get-FileHash $savedPath -Algorithm SHA256).Hash
                Check -Name "upload SHA256 matches source" -Condition ($sourceHash -eq $savedHash)
                Remove-Item $savedPath -Force -ErrorAction SilentlyContinue
            }
        }

        Remove-Item $tempFile -Force -ErrorAction SilentlyContinue
    }
}
catch {
    Check -Name "upload" -Condition $false -Detail $_.Exception.Message
}

# 5. Traversal download must be rejected
$badRelative = "../../Windows/win.ini"
$badBytes = [System.Text.Encoding]::UTF8.GetBytes($badRelative)
$badId = [Convert]::ToBase64String($badBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
$badStatus = Get-StatusCode "$BaseUrl/download/$badId"
Check -Name "traversal download rejected" -Condition ($badStatus -eq 400 -or $badStatus -eq 404) -Detail "status=$badStatus"

# 6. Uploaded answers must not appear in public file list
try {
    $listAfter = Invoke-RestMethod -Uri "$BaseUrl/api/files" -UseBasicParsing
    $publicText = $listAfter.files | ConvertTo-Json -Compress
    Check -Name "uploaded answers are not public" -Condition (-not $publicText.Contains("SmokeTest"))
}
catch {
    Check -Name "public list after upload" -Condition $false -Detail $_.Exception.Message
}

Write-Host ""
if ($failures.Count -eq 0) {
    Write-Host "All smoke tests passed." -ForegroundColor Green
    exit 0
}

Write-Host "$($failures.Count) smoke test(s) failed." -ForegroundColor Red
$failures | ForEach-Object { Write-Host " - $_" -ForegroundColor Red }
exit 1

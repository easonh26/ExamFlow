param(
    [string]$Path = ".\testdata"
)

$ErrorActionPreference = "Stop"

$shared = Join-Path $Path "shared"
$uploads = Join-Path $Path "uploads"

New-Item -ItemType Directory -Force -Path $shared | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $shared "說明") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $shared "參考資料") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $shared "圖片") | Out-Null
New-Item -ItemType Directory -Force -Path $uploads | Out-Null

$pdf = @'
%PDF-1.4
1 0 obj
<< /Type /Catalog /Pages 2 0 R >>
endobj
2 0 obj
<< /Type /Pages /Kids [3 0 R] /Count 1 >>
endobj
3 0 obj
<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>
endobj
trailer
<< /Root 1 0 R >>
%%EOF
'@

[System.IO.File]::WriteAllText((Join-Path $shared "期中考試題.pdf"), $pdf, (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllText((Join-Path $shared "說明\作答格式說明.docx"), "ExamFlow test document", (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllText((Join-Path $shared "參考資料\reference-materials.zip"), "fake zip content", (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllText((Join-Path $shared "圖片\題目圖.png"), "fake png content", (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllText((Join-Path $shared "空檔案.txt"), "", (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllText((Join-Path $shared "檔名 有空格.txt"), "spaces", (New-Object System.Text.UTF8Encoding($false)))

$largePath = Join-Path $shared "large-50mb.bin"
$stream = [System.IO.File]::Open($largePath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
try {
    $stream.SetLength(50MB)
}
finally {
    $stream.Dispose()
}

Write-Host "Test data created." -ForegroundColor Green
Write-Host "Shared  : $shared"
Write-Host "Uploads : $uploads"
Write-Host ""
Get-ChildItem -Path $shared -Recurse -File |
    Select-Object FullName, Length |
    Format-Table -AutoSize

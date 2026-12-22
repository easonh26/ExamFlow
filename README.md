# ExamFlow

[繁體中文](#繁體中文) | [English](#english)

ExamFlow 是一個簡潔的 WPF 考試入口與收卷分發工具，用於分享考試檔案、收集學生提交的答案，並依助教名單分派批改。

ExamFlow is a lightweight WPF exam portal for sharing exam files, collecting student submissions, and distributing them to teaching assistants by roster.

---

## 繁體中文

ExamFlow 是一個簡潔的 WPF 考試入口與收卷分發工具，用於分享考試檔案、收集學生提交的答案，並依助教名單分派批改。

從 Windows 桌面應用程式啟動本機網頁伺服器。開始服務前，教師可設定入口品牌、主題、語言、上傳欄位與檔名規則。考試結束後匯入「學生＋助教」名單，ExamFlow 會把每份提交複製到對應助教的資料夾，並產生分發報告。

桌面介面目前為繁體中文；學生入口支援繁體中文與英文。

### 功能

- **可設定的學生入口**：可自訂品牌名稱、標誌文字、眉標、主標題、副標題、公告、頁尾、主題預設與自訂主色。內建五種主題，並自動調整文字對比度。
- **雙語入口**：內建繁體中文與英文字串，可分別自訂兩種語言的文案，訪客的語言選擇會存在瀏覽器 cookie 中。
- **下載頁面**：瀏覽與搜尋分享檔案、下載個別檔案（支援 Range），並提供本地化的空狀態與錯誤訊息。
- **答案上傳**：結構化的學生欄位（姓名、學號、座號、系級、班級）可各自設定是否啟用與必填。
- **單檔或多檔上傳**：預設一次只能上傳一個檔案；開始服務前可開啟多檔上傳，並設定每次上限（2–10 個）。
- **整批原子提交**：同一次提交的所有檔案會一起驗證、一起儲存；失敗時不會留下部分檔案或中繼資料。
- **檔名驗證**：可選用命名規則，例如 `{className}_{name}`，支援固定文字與 `*` 萬用字元；規則不會被當成正規表達式執行。
- **結構化提交中繼資料**：學生欄位與檔案資訊會和顯示用檔名分開儲存於 `<UploadFolder>\.quizsys\submissions.json`。
- **工作階段鎖定**：考試設定在服務啟動時套用，服務運作期間不可修改；可從儀表板暫停與恢復上傳，不需重啟服務。
- **批改分發**：匯入包含助教欄的 `.xlsx`（第一張工作表）或 `.csv` 名單，對應欄位、勾選比對鍵、預覽錯誤，再將檔案複製到各助教與學生的資料夾。
- **安全分發**：只複製檔案，不移動或修改原始檔。每次執行使用新的時間戳記輸出資料夾，先寫入暫存再完成，未匹配的提交放在獨立資料夾，並輸出 UTF-8 CSV 報告。沒有學生資料的舊上傳檔只會列為未追蹤，不會猜測分類。
- **設定備份**：可匯出與匯入版本化的 JSON 設定檔；資料夾路徑只留在目前電腦，不會被匯出，也不會被匯入覆蓋。
- **現代化桌面介面**：自訂樣式的 WPF 控制項（勾選框、下拉選單、頁籤、細捲軸、工具提示）、使用 Windows 系統選色對話方塊設定自訂主色，以及多解析度應用程式圖示。

### 系統需求

#### 執行已建置的程式

- 64 位元 Windows（x64；Windows on ARM 請使用 `win-arm64` 發佈）。
- 使用自包含（self-contained）發佈版本時，不需要另外安裝 .NET。

#### 建置與測試

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- 執行 WPF 應用程式需要 Windows。
- 執行選用的 Playwright 瀏覽器測試需要 Node.js 與 npm。
- 測試專案與開發用網頁主機可在 macOS／Linux 建置與測試；WPF 專案只能在 Windows 執行。

### 快速開始

在 Windows 的專案根目錄執行：

```powershell
dotnet restore .\quiz_sys.slnx
dotnet build .\quiz_sys.slnx -c Release
dotnet run --project .\quiz_sys\quiz_sys.csproj -c Release
```

首次啟動會在 `%LOCALAPPDATA%\ExamFlow` 建立設定資料夾。

1. 開啟 **系統設定**，選擇分享資料夾與上傳資料夾；需要時設定連接埠、上傳上限、防火牆規則、自動啟動與防止睡眠。
2. 開啟 **考前設定**，設定入口品牌、主題、中英文文案、預設語言、上傳方式、學生欄位與可選的檔名規則。
3. 儲存設定後回到 **儀表板** 啟動服務，學生可使用的網址會列在頁面上。
4. 使用 **暫停上傳／恢復上傳** 在服務不中斷的情況下控制收件。
5. 考試結束後停止服務，開啟 **批改分發**，將提交分派給助教。

### 發佈單一執行檔

專案包含發佈腳本，會先執行測試、清空舊輸出資料夾、發佈自包含單一執行檔，再建立 ZIP：

```powershell
.\scripts\Publish.ps1
```

預期產物：

```text
publish\win-x64\ExamFlow.exe
publish\ExamFlow-win-x64.zip
```

可選參數：

```powershell
.\scripts\Publish.ps1 -Configuration Release -Runtime win-x64 -Output publish\win-x64
```

發佈腳本使用的選項：

- `-c Release`
- `-r win-x64`
- `--self-contained true`
- `-p:PublishSingleFile=true`
- `-p:IncludeNativeLibrariesForSelfExtract=true`
- `-p:EnableCompressionInSingleFile=true`
- `-p:DebugType=None`
- `-p:DebugSymbols=false`

腳本會拒絕清空磁碟根目錄、專案根目錄或專案根目錄的上層資料夾。請注意發佈的執行檔未經簽章，從網路下載後 Windows SmartScreen 可能會顯示警告。

### 使用 Visual Studio 發佈

在方案總管對 `quiz_sys` 專案按右鍵，選擇 **Publish…**，目標選 **Folder**，使用 `Release`、`net10.0-windows`、`Self-contained`、`win-x64`，並勾選 **Produce single file**。完整驗證步驟見 [docs/WINDOWS-CHECKLIST.md](docs/WINDOWS-CHECKLIST.md)。

### 學生入口概覽

- **首頁**：設定的品牌、主視覺文案、可選公告、醒目的上傳行動區、檔案搜尋與可下載的分享檔案。
- **上傳頁**：本地化表單、可設定的學生欄位、拖放選檔、可選多檔清單、即時檔名規則提示與上傳進度。
- **語言切換**：位於頁首；偏好設定會存在 `portal_lang` cookie 中約一年。
- **安全標頭**：伺服器會送出 Content Security Policy、`X-Content-Type-Options`、`X-Frame-Options`、`Referrer-Policy` 與限制較嚴的 `Permissions-Policy`。

### 批改分發

請在服務停止時開啟 **批改分發**。

1. 選擇名單檔案：
   - `.xlsx`：只讀取第一張工作表。
   - `.csv`：支援 UTF-8（含或不含 BOM）或 Big5，可自動偵測編碼。
   - 每一列代表一位學生，並需包含助教欄。
   - 若檔案上方有標題或說明列，可選擇真正的標題列。
2. 確認系統建議的欄位對應：助教、學號、姓名、班級、系級、座號。
3. 勾選一個或多個比對鍵。預設優先使用學號；沒有學號時建議姓名＋班級或姓名＋系級。只使用姓名或座號會顯示警告。
4. 選擇輸出資料夾，不可與分享資料夾或上傳資料夾重疊。
5. 檢查預覽、阻止執行的錯誤、警告、已匹配／未匹配檔案、缺交學生與未追蹤舊檔。
6. 執行分發，結果會寫入新的執行資料夾，例如：

```text
<輸出資料夾>\
└─ 分發_yyyyMMdd-HHmmss\
   ├─ <助教名稱>\
   │  └─ <學號_姓名_班級>\
   │     └─ <提交檔案>
   ├─ _未匹配\
   └─ 分發報告.csv
```

分發只複製檔案；上傳資料夾中的原始檔不會被更動，再次執行也會建立新資料夾，不會覆寫先前的結果。

### 設定與資料位置

| 項目 | 預設位置 |
| --- | --- |
| 應用程式設定（系統設定＋考前設定） | `%LOCALAPPDATA%\ExamFlow\settings.json` |
| 日誌 | `%LOCALAPPDATA%\ExamFlow\logs\app-yyyyMMdd.log` |
| 預設上傳資料夾（新安裝） | `%USERPROFILE%\Documents\ExamFlow\Uploads` |
| 提交中繼資料 | `<UploadFolder>\.quizsys\submissions.json` |
| 預設分發輸出資料夾 | `%USERPROFILE%\Documents\ExamFlow\Distributions` |
| 匯出的設定檔 | 儲存對話方塊選擇的位置；`.json` |
| 訪客語言偏好 | 訪客瀏覽器中的 `portal_lang` cookie |

分享資料夾與上傳資料夾由教師選擇並記錄於 `settings.json`。舊的 `%LOCALAPPDATA%\QuizSys` 資料夾不會被讀取、搬移或刪除。

#### 匯出與匯入設定

**系統設定** 中的「匯出與匯入設定」卡片可匯出已儲存的設定，並在日後匯入：

- 匯出檔使用 `ExamFlow.Settings` 格式，版本為 1。
- 匯出檔刻意不包含資料夾路徑（`SharedFolder`、`UploadFolder`）。
- 匯入會取代可攜的系統設定（連接埠、上傳上限、自動啟動、防止睡眠）與完整考前設定，但保留目前電腦的資料夾路徑。
- 無效、格式錯誤、過大、版本不支援或違反規則的檔案會被拒絕，目前設定維持不變。

### 專案結構

```text
quiz_sys/                 WPF 桌面應用程式
  Assets/                 應用程式圖示（.svg 原稿與多尺寸 .ico）
  Services/               檔案選擇、防火牆、電源、Shell、選色對話方塊
  ViewModels/             MVVM ViewModel
  Views/                  WPF 檢視與 XAML
  Resources/Styles.xaml   共用樣式與隱式控制項範本
QuizSys.Core/             領域模型、設定、上傳、分發與網頁伺服器
  Web/                    內嵌 HTML、CSS、JS 與 zh-Hant／en 語系目錄
QuizSys.Tests/            xUnit 單元測試與 HTTP 整合測試
e2e/                      Playwright 瀏覽器測試與測試主機啟動器
tools/QuizSys.DevHost/    僅開發用的網頁主機（不會發佈）
scripts/                  測試、發佈、冒煙測試與測試資料腳本
docs/WINDOWS-CHECKLIST.md Windows WPF 手動驗證清單
```

`QuizSys.Core` 與 `QuizSys.Tests` 保留原專案名稱以維持延續性；實際發佈的應用程式名稱為 ExamFlow。

### 測試

在專案根目錄執行單元與 HTTP 整合測試：

```bash
dotnet test QuizSys.Tests/QuizSys.Tests.csproj
```

在 Windows 執行完整檢查：

```powershell
.\scripts\Run-Tests.ps1
```

這會以警告視為錯誤進行建置、執行測試與覆蓋率、檢查格式，以及檢查套件弱點。

執行 Playwright 瀏覽器測試（macOS／Linux，或已安裝 Node.js 的 Windows）：

```bash
bash scripts/Run-Web-E2E.sh
```

腳本會在需要時安裝 npm 套件、安裝 Playwright Chromium、建置開發用網頁主機並執行測試。瀏覽器測試涵蓋首頁版面、下載按鈕文字置中、桌面與手機響應式版面、主題與文案設定、語言切換、多檔上傳、檔名規則，以及英文版單檔上傳驗證。

其他腳本：

- `scripts/Smoke-Test.ps1`：對執行中的伺服器進行 HTTP 冒煙測試。
- `scripts/Wpf-Smoke.ps1`：啟動建置好的 `ExamFlow.exe`，確認 WPF 程式可提供入口網頁。
- `scripts/New-TestData.ps1`：建立手動測試用的範例檔案。

### 安全注意事項

ExamFlow 是為受信任的本機網路設計。它使用純 HTTP、沒有使用者帳號，上傳 token 嵌在上傳頁中用於將上傳請求綁定到目前伺服器工作階段，不提供對抗不受信任網路的驗證或加密。請勿直接將伺服器暴露在公網；應在受控的區域網路或適當的反向代理／VPN 後方使用。

上傳時會在上傳資料夾使用 `.part` 暫存檔，程式啟動時會清理過期的暫存檔。分發流程會驗證路徑、拒絕重疊的資料夾、把報告寫入新的執行資料夾，並在匯出 CSV 時防範試算表公式注入。

### 貢獻

歡迎提出 Issue 與 Pull Request。提交變更前請：

1. 盡量把領域行為放在可跨平台測試的 `QuizSys.Core`。
2. 在 `QuizSys.Tests` 新增或更新測試（入口 UI 行為則更新 `e2e/`）。
3. 執行測試套件與 `dotnet format quiz_sys.slnx --verify-no-changes`。
4. 若桌面 UI 行為有變更，更新 `docs/WINDOWS-CHECKLIST.md`。

### 授權

ExamFlow 以 [MIT License](LICENSE) 釋出。

---

## English

ExamFlow is a lightweight WPF exam portal for sharing exam files, collecting student submissions, and distributing them to teaching assistants by roster.

It runs a local web server from a Windows desktop application. Before starting the service, the instructor configures the portal branding, theme, language, upload fields, and file-name rules. After the exam, the instructor imports a student/TA roster and ExamFlow copies each submission into the corresponding TA's folder together with a distribution report.

The desktop interface is currently in Traditional Chinese. The student portal supports Traditional Chinese and English.

### Features

- **Configurable student portal** — Customize the brand name, logo mark, eyebrow text, title, subtitle, notice, footer, theme preset, and custom primary color. Five built-in themes are available, and text contrast is adjusted automatically.
- **Bilingual portal** — Built-in Traditional Chinese and English strings, customizable copy for each language, and a language switch stored per visitor in a browser cookie.
- **Download page** — Browse and search shared files, download individual files with range support, and see localized empty/error states.
- **Answer upload** — Structured student fields (Name, Student ID, Seat No., Department / Year, Class) can each be enabled and marked required.
- **Single or multiple file uploads** — Single file by default; multiple files and a per-submission limit (2–10) can be enabled before starting the service.
- **Atomic submissions** — All files in one submission are validated and saved together. A failure does not leave partial files or metadata.
- **File-name validation** — Optional naming rules such as `{className}_{name}` with literal text and a `*` wildcard. Rules are not evaluated as regular expressions.
- **Structured submission metadata** — Student fields and file information are stored separately from display file names in `<UploadFolder>\.quizsys\submissions.json`.
- **Session lock** — Exam settings are captured when the service starts and cannot be edited while it is running. Uploads can be paused and resumed from the dashboard without restarting the service.
- **Grading distribution** — Import an `.xlsx` (first worksheet) or `.csv` roster with a TA column, map columns, choose match keys, preview errors, then copy files into per-TA and per-student folders.
- **Safe distribution** — Files are copied, never moved or modified. Runs use a new timestamped output folder, stage files before publishing the run, preserve unmatched submissions in a separate folder, and write a UTF-8 CSV report. Legacy uploads without student metadata are reported as untracked and are not guessed.
- **Settings backup** — Export and import a versioned JSON settings file. Folder paths stay on the current computer and are never included in an export or overwritten by an import.
- **Modern desktop UI** — Custom styled WPF controls (check boxes, combo boxes, tabs, thin scrollbars, tool tips), a Windows system color dialog for the custom primary color, and a multi-resolution application icon.

### Requirements

#### To run the built application

- 64-bit Windows (x64; use `win-arm64` when publishing for Windows on ARM).
- No separate .NET installation is required when using the self-contained release build.

#### To build and test

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Windows for running the WPF application.
- Node.js and npm for the optional Playwright browser tests.
- The test projects and the web host can be built and tested on macOS/Linux; the WPF project is Windows-only.

### Getting started

From the repository root on Windows:

```powershell
dotnet restore .\quiz_sys.slnx
dotnet build .\quiz_sys.slnx -c Release
dotnet run --project .\quiz_sys\quiz_sys.csproj -c Release
```

The first launch creates the settings folder at `%LOCALAPPDATA%\ExamFlow`.

1. Open **系統設定** (System settings) and choose a shared folder and an upload folder. Set the port, upload limit, firewall rule, auto-start, and sleep behavior if needed.
2. Open **考前設定** (Exam setup) and configure the portal branding, theme, copy, default language, upload mode, student fields, and optional file-name rule.
3. Save the settings, return to **儀表板** (Dashboard), and start the service. Student URLs are listed there.
4. Use **暫停上傳 / 恢復上傳** to control submissions while the service keeps running.
5. After the exam, stop the service and open **批改分發** (Grading distribution) to assign submissions to TAs.

### Publishing a standalone executable

The repository includes a publish script that runs the tests, cleans the previous output folder, publishes a self-contained single-file executable, and creates a ZIP:

```powershell
.\scripts\Publish.ps1
```

Expected output:

```text
publish\win-x64\ExamFlow.exe
publish\ExamFlow-win-x64.zip
```

Optional parameters:

```powershell
.\scripts\Publish.ps1 -Configuration Release -Runtime win-x64 -Output publish\win-x64
```

The publish script uses:

- `-c Release`
- `-r win-x64`
- `--self-contained true`
- `-p:PublishSingleFile=true`
- `-p:IncludeNativeLibrariesForSelfExtract=true`
- `-p:EnableCompressionInSingleFile=true`
- `-p:DebugType=None`
- `-p:DebugSymbols=false`

The script refuses to clean filesystem roots, the repository root, or a parent of the repository root. Keep in mind that the published executable is unsigned; Windows SmartScreen may show a warning when it is downloaded from the internet.

### Publishing from Visual Studio

Right-click the `quiz_sys` project and choose **Publish…**, then select **Folder**. Use `Release`, `net10.0-windows`, `Self-contained`, `win-x64`, and enable **Produce single file**. See [docs/WINDOWS-CHECKLIST.md](docs/WINDOWS-CHECKLIST.md) for the full verification steps.

### Student portal overview

- **Home** — Configured branding, hero copy, optional notice, a prominent upload call-to-action, file search, and downloadable shared files.
- **Upload page** — Localized form with configurable student fields, drag-and-drop file selection, optional multi-file list, live file-name rule feedback, and progress reporting.
- **Language switch** — Available in the header; the preference is stored in the `portal_lang` cookie for one year.
- **Security headers** — The server sends a Content Security Policy, `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, and a restrictive `Permissions-Policy`.

### Grading distribution

Open **批改分發** while the service is stopped.

1. Choose a roster file:
   - `.xlsx`: the first worksheet is read.
   - `.csv`: UTF-8 (with or without BOM) or Big5; automatic encoding detection is available.
   - Each row represents one student and includes a TA column.
   - The header row can be selected if the file has title rows above the actual header.
2. Confirm the suggested column mapping for TA, Student ID, Name, Class, Department / Year, and Seat No.
3. Choose one or more match keys. The default prefers Student ID; otherwise Name + Class or Name + Department / Year. Weak keys such as Name or Seat No. alone produce a warning.
4. Pick an output folder. It must not overlap the shared folder or the upload folder.
5. Review the preview, blocking errors, warnings, matched/unmatched files, missing students, and untracked legacy files.
6. Run the distribution. Output is written to a new run folder such as:

```text
<Output Folder>\
└─ 分發_yyyyMMdd-HHmmss\
   ├─ <TA name>\
   │  └─ <Student ID_Name_Class>\
   │     └─ <submission files>
   ├─ _未匹配\
   └─ 分發報告.csv
```

Distribution is copy-only. Original files in the upload folder remain untouched, and running it again creates a new folder instead of overwriting an earlier run.

### Settings and data locations

| Item | Default location |
| --- | --- |
| Application settings (system + exam setup) | `%LOCALAPPDATA%\ExamFlow\settings.json` |
| Logs | `%LOCALAPPDATA%\ExamFlow\logs\app-yyyyMMdd.log` |
| Default upload folder (new installations) | `%USERPROFILE%\Documents\ExamFlow\Uploads` |
| Submission metadata | `<UploadFolder>\.quizsys\submissions.json` |
| Default distribution output | `%USERPROFILE%\Documents\ExamFlow\Distributions` |
| Exported settings file | Anywhere selected in the save dialog; `.json` |
| Portal language preference | `portal_lang` cookie in the visitor's browser |

The shared folder and upload folder are chosen by the instructor and stored in `settings.json`. The legacy `%LOCALAPPDATA%\QuizSys` folder is not read, migrated, or deleted.

#### Importing and exporting settings

The **匯出與匯入設定** card in **系統設定** can export the saved settings and import them later:

- Export files use the `ExamFlow.Settings` format, version 1.
- Folder paths (`SharedFolder`, `UploadFolder`) are deliberately omitted from exports.
- Import replaces portable system settings (port, upload limit, auto-start, sleep behavior) and the complete exam setup, while keeping the current computer's folder paths.
- Invalid, malformed, oversized, unsupported-version, or rule-breaking files are rejected without changing the current settings.

### Repository layout

```text
quiz_sys/                 WPF desktop application
  Assets/                 Application icon (.svg source and multi-size .ico)
  Services/               File pickers, firewall, power, shell, color dialog
  ViewModels/             MVVM view models
  Views/                  WPF views and XAML
  Resources/Styles.xaml   Shared styles and implicit control templates
QuizSys.Core/             Domain models, settings, uploads, distribution, web server
  Web/                    Embedded HTML, CSS, JS, and zh-Hant/en string catalogs
QuizSys.Tests/            xUnit unit and HTTP integration tests
e2e/                      Playwright browser tests and the test host launcher
tools/QuizSys.DevHost/    Development-only web host (not published)
scripts/                  Test, publish, smoke-test, and test-data scripts
docs/WINDOWS-CHECKLIST.md Manual verification checklist for Windows WPF
```

`QuizSys.Core` and `QuizSys.Tests` keep their original project names for continuity; the distributed application is named ExamFlow.

### Testing

Run the unit and HTTP integration tests from the repository root:

```bash
dotnet test QuizSys.Tests/QuizSys.Tests.csproj
```

Run all checks on Windows:

```powershell
.\scripts\Run-Tests.ps1
```

This builds with warnings as errors, runs tests with coverage, checks formatting, and checks for vulnerable packages.

Run the Playwright browser tests (macOS/Linux or Windows with Node.js):

```bash
bash scripts/Run-Web-E2E.sh
```

The script installs npm dependencies if needed, installs Chromium for Playwright, builds the development web host, and runs the tests. Browser tests cover the home page layout, centered download buttons, responsive desktop/mobile layouts, theme and copy configuration, language switching, multi-file upload, file-name rules, and English single-file upload validation.

Additional scripts:

- `scripts/Smoke-Test.ps1` — HTTP smoke test for a running server.
- `scripts/Wpf-Smoke.ps1` — starts the built `ExamFlow.exe` and verifies that the WPF app hosts the portal.
- `scripts/New-TestData.ps1` — creates sample files for manual testing.

### Security notes

ExamFlow is designed for a trusted local network. It serves plain HTTP, has no user accounts, and the upload token is embedded in the upload page to bind upload requests to the current server session. It does not provide authentication or encryption against untrusted networks. Do not expose the server directly to the public internet; use it on a controlled LAN or behind an appropriate reverse proxy/VPN.

Temporary uploads use `.part` files in the upload folder and stale parts are cleaned up on startup. Distribution validates paths, refuses overlapping folders, writes reports to a new run folder, and guards exported CSV cells against spreadsheet formula injection.

### Contributing

Issues and pull requests are welcome. Before submitting a change:

1. Keep domain behavior in `QuizSys.Core` where it can be tested cross-platform.
2. Add or update tests in `QuizSys.Tests` (and `e2e/` for portal UI behavior).
3. Run the test suite and `dotnet format quiz_sys.slnx --verify-no-changes`.
4. Update `docs/WINDOWS-CHECKLIST.md` if desktop UI behavior changes.

### License

ExamFlow is released under the [MIT License](LICENSE).

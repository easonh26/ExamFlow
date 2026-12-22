using System.Text;

namespace QuizSys.Core.Services;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public sealed class DistributionException : Exception
{
    public DistributionException(string message) : base(message)
    {
    }

    public DistributionException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public sealed class DistributionService
{
    private const string UnmatchedFolderBaseName = "_未匹配";
    private const string ReportFileName = "分發報告.csv";

    private readonly TimeProvider _timeProvider;

    public DistributionService(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public DistributionPlan BuildPlan(
        AppSettings settings,
        RosterTable roster,
        RosterMapping mapping,
        IReadOnlyList<string> matchKeys,
        string outputRoot)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(mapping);

        var errors = new List<string>();
        var warnings = new List<string>();
        var setup = settings.ExamSetup ?? new ExamSetup();

        var outputRootFull = ValidateOutputRoot(settings, outputRoot, errors);

        var keys = (matchKeys ?? [])
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var mappingValid = ValidateMapping(roster, mapping, keys, setup, errors);

        var students = new List<RosterStudent>();
        var studentsByKey = new Dictionary<string, RosterStudent>(StringComparer.Ordinal);
        if (mappingValid)
        {
            ParseRoster(roster, mapping, keys, errors, warnings, students, studentsByKey);
            if (students.Count == 0 && errors.Count == 0)
            {
                errors.Add("名單中沒有可用的學生資料。");
            }

            if (!keys.Contains(StudentFieldKeys.StudentId, StringComparer.Ordinal)
                && keys.All(key => key is StudentFieldKeys.Name or StudentFieldKeys.SeatNo))
            {
                warnings.Add("只以姓名或座號比對可能產生歧義，建議改用學號，或加上班級／系級。");
            }
        }

        var assignments = new List<DistributionAssignment>();
        var missingStudents = new List<RosterStudent>();
        var untrackedFiles = new List<string>();
        var multipleStudents = 0;

        if (!string.IsNullOrWhiteSpace(settings.UploadFolder))
        {
            SubmissionManifest? manifest = null;
            try
            {
                manifest = new SubmissionStore(settings.UploadFolder).Load();
            }
            catch (SubmissionStoreException ex)
            {
                errors.Add("無法讀取上傳紀錄，請確認上傳資料夾內容完整：" + ex.Message);
            }

            if (manifest is not null)
            {
                var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                ValidateManifestFiles(settings.UploadFolder, manifest, errors, referenced);
                untrackedFiles.AddRange(FindUntrackedFiles(settings.UploadFolder, referenced));
                if (untrackedFiles.Count > 0)
                {
                    warnings.Add($"有 {untrackedFiles.Count} 個舊上傳檔案沒有學生資料，不會納入分發。");
                }

                if (mappingValid && students.Count > 0)
                {
                    var layout = BuildLayout(students);
                    var matchedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                    var usedUnmatchedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var submission in manifest.Submissions)
                    {
                        var key = BuildSubmissionKey(keys, submission.Fields);
                        RosterStudent? student = null;
                        if (key is not null)
                        {
                            studentsByKey.TryGetValue(key, out student);
                        }

                        if (student is not null)
                        {
                            var target = layout.StudentFolders[student.Key];
                            var relativeDirectory = Path.Combine(target.TaFolder, target.StudentFolder);
                            assignments.Add(new DistributionAssignment
                            {
                                Submission = submission,
                                Matched = true,
                                Student = student,
                                TaName = student.TaName,
                                TaFolder = target.TaFolder,
                                StudentFolder = target.StudentFolder,
                                OutputRelativeDirectory = relativeDirectory
                            });
                            matchedCounts[student.Key] = matchedCounts.GetValueOrDefault(student.Key) + 1;
                        }
                        else
                        {
                            var attemptFolder = MakeUnique(
                                FileNamePolicy.SanitizePathSegment(
                                    $"{submission.SubmittedAt:yyyyMMdd-HHmmss}_{submission.Id}",
                                    80,
                                    "submission"),
                                usedUnmatchedFolders);
                            assignments.Add(new DistributionAssignment
                            {
                                Submission = submission,
                                Matched = false,
                                OutputRelativeDirectory = Path.Combine(layout.UnmatchedFolder, attemptFolder)
                            });
                        }
                    }

                    multipleStudents = matchedCounts.Count(pair => pair.Value > 1);
                    if (multipleStudents > 0)
                    {
                        warnings.Add($"有 {multipleStudents} 位學生提交多次，所有提交都會保留並分發。");
                    }

                    var matchedStudentKeys = matchedCounts.Keys.ToHashSet(StringComparer.Ordinal);
                    missingStudents.AddRange(students.Where(student => !matchedStudentKeys.Contains(student.Key)));
                    if (missingStudents.Count > 0)
                    {
                        warnings.Add($"名單中有 {missingStudents.Count} 位學生尚未上傳。");
                    }
                }
            }
        }
        else
        {
            errors.Add("尚未設定上傳資料夾。");
        }

        return new DistributionPlan
        {
            Settings = settings,
            OutputRoot = outputRootFull,
            Errors = errors,
            Warnings = warnings,
            Assignments = assignments,
            Students = students,
            MissingStudents = missingStudents,
            UntrackedFiles = untrackedFiles
        };
    }

    public async Task<DistributionResult> ExecuteAsync(DistributionPlan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.CanExecute)
        {
            throw new DistributionException(string.Join(Environment.NewLine, plan.Errors));
        }

        var outputRoot = plan.OutputRoot;
        if (string.IsNullOrWhiteSpace(outputRoot))
        {
            throw new DistributionException("請選擇輸出資料夾。");
        }

        string? stagingDirectory = null;
        try
        {
            Directory.CreateDirectory(outputRoot);
            var now = _timeProvider.GetLocalNow();
            var runName = ChooseRunName(outputRoot, now);
            var finalDirectory = Path.Combine(outputRoot, runName);
            stagingDirectory = Path.Combine(outputRoot, $".staging-{Guid.NewGuid():N}");
            if (Directory.Exists(stagingDirectory) || File.Exists(stagingDirectory))
            {
                throw new DistributionException("無法建立暫存資料夾，請確認輸出資料夾的權限。");
            }

            Directory.CreateDirectory(stagingDirectory);

            var uploadFolder = plan.Settings.UploadFolder;
            var filesCopied = 0;
            var bytesCopied = 0L;

            foreach (var assignment in plan.Assignments)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var targetDirectory = Path.Combine(stagingDirectory, assignment.OutputRelativeDirectory);
                if (!PathSafety.IsSameOrUnder(stagingDirectory, targetDirectory))
                {
                    throw new DistributionException("分發路徑不合法。");
                }

                Directory.CreateDirectory(targetDirectory);

                foreach (var file in assignment.Submission.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!PathSafety.TryResolveUnderRoot(uploadFolder, file.SavedName, out var sourcePath)
                        || !File.Exists(sourcePath))
                    {
                        throw new DistributionException($"找不到上傳檔案：{file.SavedName}。");
                    }

                    var targetPath = Path.Combine(targetDirectory, file.SavedName);
                    if (!PathSafety.IsSameOrUnder(stagingDirectory, targetPath))
                    {
                        throw new DistributionException("分發檔名不合法。");
                    }

                    await CopyFileAsync(sourcePath, targetPath, cancellationToken);
                    filesCopied++;
                    bytesCopied += file.SizeBytes;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var reportPath = Path.Combine(stagingDirectory, ReportFileName);
            var reportContent = BuildReport(plan);
            var preamble = Encoding.UTF8.GetPreamble();
            var reportBytes = new byte[preamble.Length + Encoding.UTF8.GetByteCount(reportContent)];
            preamble.CopyTo(reportBytes, 0);
            Encoding.UTF8.GetBytes(reportContent, 0, reportContent.Length, reportBytes, preamble.Length);
            await File.WriteAllBytesAsync(reportPath, reportBytes, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(stagingDirectory, finalDirectory);
            stagingDirectory = null;

            return new DistributionResult
            {
                RunDirectory = finalDirectory,
                ReportPath = Path.Combine(finalDirectory, ReportFileName),
                FilesCopied = filesCopied,
                MatchedFiles = plan.MatchedFiles,
                UnmatchedFiles = plan.UnmatchedFiles,
                MissingStudents = plan.MissingStudents.Count,
                UntrackedFiles = plan.UntrackedFiles.Count,
                BytesCopied = bytesCopied
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (DistributionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DistributionException("分發失敗：" + ex.Message, ex);
        }
        finally
        {
            if (stagingDirectory is not null)
            {
                TryDeleteDirectory(stagingDirectory);
            }
        }
    }

    private static string ValidateOutputRoot(AppSettings settings, string outputRoot, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(outputRoot))
        {
            errors.Add("請選擇輸出資料夾。");
            return string.Empty;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(outputRoot.Trim());
        }
        catch
        {
            errors.Add("輸出資料夾路徑不合法。");
            return string.Empty;
        }

        if (File.Exists(fullPath))
        {
            errors.Add("輸出資料夾路徑是一般檔案，請選擇資料夾。");
        }

        if (FolderOverlapValidator.AreOverlapping(settings.SharedFolder, fullPath))
        {
            errors.Add("輸出資料夾不可與分享資料夾重疊，以免答案被公開下載。");
        }

        if (FolderOverlapValidator.AreOverlapping(settings.UploadFolder, fullPath))
        {
            errors.Add("輸出資料夾不可與上傳資料夾重疊。");
        }

        return fullPath;
    }

    private static bool ValidateMapping(
        RosterTable roster,
        RosterMapping mapping,
        IReadOnlyList<string> keys,
        ExamSetup setup,
        List<string> errors)
    {
        var startErrorCount = errors.Count;
        if (keys.Count == 0)
        {
            errors.Add("請選擇至少一個比對欄位（例如學號）。");
        }

        foreach (var key in keys)
        {
            if (!StudentFieldPolicy.IsKnownKey(key))
            {
                errors.Add("比對欄位不正確。");
                continue;
            }

            var setting = setup.Field(key);
            if (setting is null || !setting.Enabled)
            {
                errors.Add($"比對欄位「{FieldLabel(key)}」在這次考試沒有啟用。");
            }

            if (!mapping.FieldColumns.TryGetValue(key, out var column) || column < 0)
            {
                errors.Add($"名單尚未對應「{FieldLabel(key)}」欄位。");
            }
            else if (column >= roster.Headers.Count)
            {
                errors.Add($"「{FieldLabel(key)}」對應的名單欄位不存在。");
            }
        }

        if (mapping.TaColumn < 0 || mapping.TaColumn >= roster.Headers.Count)
        {
            errors.Add("請選擇名單中的「助教」欄位。");
        }

        foreach (var (key, column) in mapping.FieldColumns)
        {
            if (column < 0)
            {
                continue;
            }

            if (!StudentFieldPolicy.IsKnownKey(key) || column >= roster.Headers.Count)
            {
                errors.Add("名單欄位對應不正確，請重新選擇。");
                break;
            }
        }

        return errors.Count == startErrorCount;
    }

    private static void ParseRoster(
        RosterTable roster,
        RosterMapping mapping,
        IReadOnlyList<string> keys,
        List<string> errors,
        List<string> warnings,
        List<RosterStudent> students,
        Dictionary<string, RosterStudent> studentsByKey)
    {
        foreach (var row in roster.Rows)
        {
            var taName = roster.Cell(row, mapping.TaColumn).Trim();
            if (taName.Length == 0)
            {
                errors.Add($"第 {row.RowNumber} 列沒有填寫助教。");
                continue;
            }

            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, column) in mapping.FieldColumns)
            {
                if (column >= 0 && column < roster.Headers.Count)
                {
                    fields[key] = roster.Cell(row, column).Trim();
                }
            }

            var missing = new List<string>();
            var normalizedParts = new List<string>(keys.Count);
            foreach (var key in keys)
            {
                if (!fields.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
                {
                    missing.Add(FieldLabel(key));
                }
                else
                {
                    normalizedParts.Add(StudentFieldPolicy.NormalizeForMatch(key, raw));
                }
            }

            if (missing.Count > 0)
            {
                errors.Add($"第 {row.RowNumber} 列缺少{string.Join("、", missing)}。");
                continue;
            }

            var studentKey = string.Join("\u001f", normalizedParts);
            if (studentsByKey.TryGetValue(studentKey, out var existing))
            {
                if (string.Equals(
                    StudentFieldPolicy.NormalizeText(existing.TaName),
                    StudentFieldPolicy.NormalizeText(taName),
                    StringComparison.Ordinal))
                {
                    warnings.Add($"第 {row.RowNumber} 列與第 {existing.RowNumber} 列是重複學生，已合併。");
                }
                else
                {
                    errors.Add($"第 {row.RowNumber} 列與第 {existing.RowNumber} 列是同一學生，但助教不同（{taName} / {existing.TaName}）。");
                }

                continue;
            }

            var student = new RosterStudent
            {
                RowNumber = row.RowNumber,
                Key = studentKey,
                TaName = taName,
                Fields = fields
            };
            studentsByKey[studentKey] = student;
            students.Add(student);
        }
    }

    private static void ValidateManifestFiles(
        string uploadFolder,
        SubmissionManifest manifest,
        List<string> errors,
        HashSet<string> referenced)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var submission in manifest.Submissions)
        {
            foreach (var file in submission.Files)
            {
                var savedName = file.SavedName;
                var looksSafe = !string.IsNullOrWhiteSpace(savedName)
                    && string.Equals(Path.GetFileName(savedName), savedName, StringComparison.Ordinal)
                    && !savedName.Contains('/')
                    && !savedName.Contains('\\')
                    && savedName is not "." and not "..";
                if (!looksSafe)
                {
                    errors.Add($"上傳紀錄含有不合法的檔名（提交 {submission.Id}）。");
                    continue;
                }

                if (owners.TryGetValue(savedName, out var owner))
                {
                    errors.Add($"上傳紀錄中的檔案重複出現（{savedName}，提交 {owner} 與 {submission.Id}）。");
                    continue;
                }

                owners[savedName] = submission.Id;
                referenced.Add(savedName);

                if (!PathSafety.TryResolveUnderRoot(uploadFolder, savedName, out var fullPath) || !File.Exists(fullPath))
                {
                    errors.Add($"找不到上傳檔案：{savedName}（提交 {submission.Id}）。");
                }
            }
        }
    }

    private static IReadOnlyList<string> FindUntrackedFiles(string uploadFolder, HashSet<string> referenced)
    {
        if (string.IsNullOrWhiteSpace(uploadFolder) || !Directory.Exists(uploadFolder))
        {
            return Array.Empty<string>();
        }

        try
        {
            return Directory.EnumerateFiles(uploadFolder, "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name)
                    && !name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                    && !referenced.Contains(name))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray()!;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static string? BuildSubmissionKey(IReadOnlyList<string> keys, IReadOnlyDictionary<string, string> fields)
    {
        var parts = new List<string>(keys.Count);
        foreach (var key in keys)
        {
            if (!fields.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            parts.Add(StudentFieldPolicy.NormalizeForMatch(key, raw));
        }

        return string.Join("\u001f", parts);
    }

    private static DistributionLayout BuildLayout(IReadOnlyList<RosterStudent> students)
    {
        var usedTopLevel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var taFolders = new Dictionary<string, string>(StringComparer.Ordinal);
        var studentFolders = new Dictionary<string, StudentTarget>(StringComparer.Ordinal);
        var usedStudentsByTa = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var student in students)
        {
            var taKey = StudentFieldPolicy.NormalizeText(student.TaName);
            if (!taFolders.TryGetValue(taKey, out var taFolder))
            {
                taFolder = MakeUnique(
                    FileNamePolicy.SanitizePathSegment(student.TaName, 60, "助教"),
                    usedTopLevel);
                taFolders[taKey] = taFolder;
                usedStudentsByTa[taFolder] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            var labelParts = new List<string>();
            foreach (var key in new[]
                     {
                         StudentFieldKeys.StudentId,
                         StudentFieldKeys.Name,
                         StudentFieldKeys.ClassName,
                         StudentFieldKeys.Department,
                         StudentFieldKeys.SeatNo
                     })
            {
                if (student.Fields.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                {
                    labelParts.Add(value.Trim());
                }
            }

            var baseName = labelParts.Count > 0 ? string.Join("_", labelParts) : "student";
            var studentFolder = MakeUnique(
                FileNamePolicy.SanitizePathSegment(baseName, 70, "student"),
                usedStudentsByTa[taFolder]);
            studentFolders[student.Key] = new StudentTarget(taFolder, studentFolder);
        }

        var unmatchedFolder = MakeUnique(UnmatchedFolderBaseName, usedTopLevel);
        return new DistributionLayout(unmatchedFolder, studentFolders);
    }

    private static string MakeUnique(string baseName, HashSet<string> used)
    {
        var candidate = baseName;
        var suffix = 2;
        while (!used.Add(candidate))
        {
            candidate = $"{baseName}_{suffix++}";
        }

        return candidate;
    }

    private static string ChooseRunName(string outputRoot, DateTimeOffset now)
    {
        var baseName = $"分發_{now:yyyyMMdd-HHmmss}";
        var candidate = baseName;
        var suffix = 2;
        while (Directory.Exists(Path.Combine(outputRoot, candidate))
               || File.Exists(Path.Combine(outputRoot, candidate)))
        {
            candidate = $"{baseName}_{suffix++}";
        }

        return candidate;
    }

    private static async Task CopyFileAsync(string sourcePath, string targetPath, CancellationToken cancellationToken)
    {
        await using var source = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var target = new FileStream(
            targetPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            64 * 1024,
            FileOptions.Asynchronous);
        await source.CopyToAsync(target, cancellationToken);
        await target.FlushAsync(cancellationToken);
    }

    private static string BuildReport(DistributionPlan plan)
    {
        var builder = new StringBuilder();
        AppendCsvLine(builder, "狀態", "助教", "姓名", "學號", "座號", "系級", "班級", "提交時間", "原始檔名", "來源檔名", "輸出相對路徑", "備註");

        var matchedGroups = plan.Assignments
            .Where(item => item.Matched)
            .GroupBy(item => item.TaFolder + "\u001f" + item.StudentFolder, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        foreach (var assignment in plan.Assignments.Where(item => item.Matched))
        {
            var groupKey = assignment.TaFolder + "\u001f" + assignment.StudentFolder;
            var group = matchedGroups[groupKey];
            var attemptNumber = group.IndexOf(assignment) + 1;
            var note = group.Count > 1 ? $"同一學生第 {attemptNumber} 筆提交" : string.Empty;
            foreach (var file in assignment.Submission.Files)
            {
                var outputRelative = assignment.OutputRelativeDirectory
                    + Path.DirectorySeparatorChar
                    + file.SavedName;
                AppendCsvLine(
                    builder,
                    "已分發",
                    assignment.TaName ?? string.Empty,
                    FieldForReport(assignment, StudentFieldKeys.Name),
                    FieldForReport(assignment, StudentFieldKeys.StudentId),
                    FieldForReport(assignment, StudentFieldKeys.SeatNo),
                    FieldForReport(assignment, StudentFieldKeys.Department),
                    FieldForReport(assignment, StudentFieldKeys.ClassName),
                    FormatTimestamp(assignment.Submission.SubmittedAt),
                    file.OriginalName,
                    file.SavedName,
                    outputRelative.Replace('\\', '/'),
                    note);
            }
        }

        foreach (var student in plan.MissingStudents)
        {
            AppendCsvLine(
                builder,
                "缺交",
                student.TaName,
                StudentField(student, StudentFieldKeys.Name),
                StudentField(student, StudentFieldKeys.StudentId),
                StudentField(student, StudentFieldKeys.SeatNo),
                StudentField(student, StudentFieldKeys.Department),
                StudentField(student, StudentFieldKeys.ClassName),
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                "名單中有此學生，但沒有上傳檔案");
        }

        foreach (var assignment in plan.Assignments.Where(item => !item.Matched))
        {
            foreach (var file in assignment.Submission.Files)
            {
                var outputRelative = assignment.OutputRelativeDirectory
                    + Path.DirectorySeparatorChar
                    + file.SavedName;
                AppendCsvLine(
                    builder,
                    "未匹配",
                    string.Empty,
                    SubmissionField(assignment.Submission, StudentFieldKeys.Name),
                    SubmissionField(assignment.Submission, StudentFieldKeys.StudentId),
                    SubmissionField(assignment.Submission, StudentFieldKeys.SeatNo),
                    SubmissionField(assignment.Submission, StudentFieldKeys.Department),
                    SubmissionField(assignment.Submission, StudentFieldKeys.ClassName),
                    FormatTimestamp(assignment.Submission.SubmittedAt),
                    file.OriginalName,
                    file.SavedName,
                    outputRelative.Replace('\\', '/'),
                    "名單中找不到對應學生");
            }
        }

        foreach (var untracked in plan.UntrackedFiles)
        {
            AppendCsvLine(
                builder,
                "未追蹤",
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                untracked,
                string.Empty,
                "上傳時沒有學生資料，未納入分發");
        }

        return builder.ToString();
    }

    private static string FieldForReport(DistributionAssignment assignment, string key)
    {
        if (assignment.Student is not null
            && assignment.Student.Fields.TryGetValue(key, out var rosterValue)
            && !string.IsNullOrWhiteSpace(rosterValue))
        {
            return rosterValue;
        }

        return SubmissionField(assignment.Submission, key);
    }

    private static string StudentField(RosterStudent student, string key) =>
        student.Fields.TryGetValue(key, out var value) ? value : string.Empty;

    private static string SubmissionField(SubmissionRecord submission, string key) =>
        submission.Fields.TryGetValue(key, out var value) ? value : string.Empty;

    private static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp.ToString("yyyy-MM-dd HH:mm:ss");

    private static void AppendCsvLine(StringBuilder builder, params string[] cells)
    {
        for (var index = 0; index < cells.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append(EscapeCsvCell(cells[index]));
        }

        builder.Append("\r\n");
    }

    private static string EscapeCsvCell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var trimmedStart = text.TrimStart();
        if (text[0] is '\t' or '\r' or '\n'
            || (trimmedStart.Length > 0 && trimmedStart[0] is '=' or '+' or '-' or '@'))
        {
            text = "'" + text;
        }

        if (text.Contains(',') || text.Contains('"') || text.Contains('\n') || text.Contains('\r'))
        {
            text = "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup failure; the staging folder is never presented as a finished run.
        }
    }

    private static string FieldLabel(string key) =>
        PortalStrings.FieldLabel(PortalLanguages.ZhHant, key);

    private sealed record StudentTarget(string TaFolder, string StudentFolder);

    private sealed record DistributionLayout(string UnmatchedFolder, Dictionary<string, StudentTarget> StudentFolders);
}

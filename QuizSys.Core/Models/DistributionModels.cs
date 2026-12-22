namespace QuizSys.Core.Models;

public sealed class RosterWorkbook
{
    public string SourcePath { get; init; } = string.Empty;
    public string SourceFormat { get; init; } = string.Empty;
    public string SheetName { get; init; } = string.Empty;
    public IReadOnlyList<RosterRow> Rows { get; init; } = Array.Empty<RosterRow>();
}

public sealed class RosterTable
{
    public string SourcePath { get; init; } = string.Empty;
    public string SheetName { get; init; } = string.Empty;
    public IReadOnlyList<string> Headers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<RosterRow> Rows { get; init; } = Array.Empty<RosterRow>();

    public string Cell(RosterRow row, int column) =>
        column >= 0 && column < row.Cells.Count ? row.Cells[column] : string.Empty;
}

public sealed class RosterRow
{
    public int RowNumber { get; init; }
    public IReadOnlyList<string> Cells { get; init; } = Array.Empty<string>();
}

public sealed class RosterMapping
{
    public int TaColumn { get; set; } = -1;

    /// <summary>Canonical student field key to roster column index.</summary>
    public Dictionary<string, int> FieldColumns { get; set; } = new(StringComparer.Ordinal);
}

public sealed class RosterStudent
{
    public int RowNumber { get; init; }
    public string Key { get; init; } = string.Empty;
    public string TaName { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> Fields { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

public sealed class DistributionAssignment
{
    public SubmissionRecord Submission { get; init; } = new();
    public bool Matched { get; init; }
    public RosterStudent? Student { get; init; }
    public string? TaName { get; init; }
    public string? TaFolder { get; init; }
    public string? StudentFolder { get; init; }
    public string OutputRelativeDirectory { get; init; } = string.Empty;
}

public sealed class DistributionPlan
{
    public AppSettings Settings { get; init; } = new();
    public string OutputRoot { get; init; } = string.Empty;
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<DistributionAssignment> Assignments { get; init; } = Array.Empty<DistributionAssignment>();
    public IReadOnlyList<RosterStudent> Students { get; init; } = Array.Empty<RosterStudent>();
    public IReadOnlyList<RosterStudent> MissingStudents { get; init; } = Array.Empty<RosterStudent>();
    public IReadOnlyList<string> UntrackedFiles { get; init; } = Array.Empty<string>();

    public int MatchedSubmissions => Assignments.Count(item => item.Matched);
    public int UnmatchedSubmissions => Assignments.Count(item => !item.Matched);
    public int MatchedFiles => Assignments.Where(item => item.Matched).Sum(item => item.Submission.Files.Count);
    public int UnmatchedFiles => Assignments.Where(item => !item.Matched).Sum(item => item.Submission.Files.Count);
    public int MultipleSubmissionStudents =>
        Assignments.Where(item => item.Matched)
            .GroupBy(item => item.SubmissionKey(), StringComparer.Ordinal)
            .Count(group => group.Count() > 1);

    public bool CanExecute => Errors.Count == 0;
}

public sealed class DistributionResult
{
    public string RunDirectory { get; init; } = string.Empty;
    public string ReportPath { get; init; } = string.Empty;
    public int FilesCopied { get; init; }
    public int MatchedFiles { get; init; }
    public int UnmatchedFiles { get; init; }
    public int MissingStudents { get; init; }
    public int UntrackedFiles { get; init; }
    public long BytesCopied { get; init; }
}

internal static class DistributionAssignmentExtensions
{
    public static string SubmissionKey(this DistributionAssignment assignment) =>
        assignment.StudentFolder is null || assignment.TaFolder is null
            ? string.Empty
            : assignment.TaFolder + "\u001f" + assignment.StudentFolder;
}

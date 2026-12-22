namespace QuizSys.Tests.Unit;

using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class SubmissionStoreTests
{
    [Fact]
    public void Load_MissingManifest_ReturnsEmpty()
    {
        using var temp = new Support.TempDirectory();
        var store = new SubmissionStore(temp.Path);

        Assert.Empty(store.Load().Submissions);
        Assert.False(File.Exists(store.ManifestPath));
    }

    [Fact]
    public void Append_WritesManifestAndRoundTripsFields()
    {
        using var temp = new Support.TempDirectory();
        var store = new SubmissionStore(temp.Path);
        var record = new SubmissionRecord
        {
            Id = "20261106-104158-abcdef01",
            SubmittedAt = new DateTimeOffset(2026, 11, 6, 10, 41, 58, TimeSpan.Zero),
            Fields = new Dictionary<string, string> { ["name"] = "王小明", ["studentId"] = "00112" },
            Files = [new SubmissionFileRecord { OriginalName = "答案.pdf", SavedName = "saved.pdf", SizeBytes = 12 }]
        };

        store.Append(record);
        var loaded = new SubmissionStore(temp.Path).Load();

        var saved = Assert.Single(loaded.Submissions);
        Assert.Equal(record.Id, saved.Id);
        Assert.Equal("王小明", saved.Fields["name"]);
        Assert.Equal("00112", saved.Fields["studentId"]);
        Assert.Equal("saved.pdf", saved.Files.Single().SavedName);
        Assert.Contains("王小明", File.ReadAllText(store.ManifestPath));
        Assert.Empty(Directory.GetFiles(store.MetadataDirectory, "*.tmp"));
    }

    [Fact]
    public void Append_DuplicateIdIsRejectedWithoutChangingManifest()
    {
        using var temp = new Support.TempDirectory();
        var store = new SubmissionStore(temp.Path);
        var record = NewRecord("same-id");

        store.Append(record);
        Assert.Throws<SubmissionStoreException>(() => store.Append(NewRecord("same-id")));
        Assert.Single(store.Load().Submissions);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{\"version\":2,\"submissions\":[]}")]
    [InlineData("{\"version\":1,\"submissions\":null}")]
    [InlineData("{\"version\":1,\"submissions\":[{\"id\":\"x\",\"files\":[{\"savedName\":\"\"}]}]}")]
    public void Load_CorruptOrUnsupportedManifest_Throws(string json)
    {
        using var temp = new Support.TempDirectory();
        var store = new SubmissionStore(temp.Path);
        Directory.CreateDirectory(store.MetadataDirectory);
        File.WriteAllText(store.ManifestPath, json);

        Assert.Throws<SubmissionStoreException>(() => store.Load());
        Assert.Throws<SubmissionStoreException>(() => store.Append(NewRecord(Guid.NewGuid().ToString("N"))));
        Assert.Equal(json, File.ReadAllText(store.ManifestPath));
    }

    [Fact]
    public async Task Append_ConcurrentWritersPreserveAllRecords()
    {
        using var temp = new Support.TempDirectory();
        var store = new SubmissionStore(temp.Path);

        var tasks = Enumerable.Range(0, 20)
            .Select(index => Task.Run(() => store.Append(NewRecord("id-" + index))))
            .ToArray();
        await Task.WhenAll(tasks);

        var loaded = store.Load();
        Assert.Equal(20, loaded.Submissions.Count);
        Assert.Equal(20, loaded.Submissions.Select(record => record.Id).Distinct().Count());
        Assert.Empty(Directory.GetFiles(store.MetadataDirectory, "*.tmp"));
    }

    private static SubmissionRecord NewRecord(string id) => new()
    {
        Id = id,
        SubmittedAt = DateTimeOffset.UtcNow,
        Fields = new Dictionary<string, string> { ["name"] = "王小明" },
        Files = [new SubmissionFileRecord { OriginalName = "a.pdf", SavedName = id + ".pdf", SizeBytes = 1 }]
    };
}

using System.Text.Json;
using System.Text.Json.Serialization;
using TenantRag.Application.Answers;
using TenantRag.Application.Evals;
using TenantRag.Domain.Evals;

namespace TenantRag.Application.UnitTests.Evals;

/// <summary>
/// The golden files in tests/golden (07 §2) are imported as they are, so each must read like the
/// import reads it and pass its checks. Pages are checked against the real PDFs when importing.
/// </summary>
public sealed class GoldenFilesTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Theory]
    [InlineData("northwind.json", "nw-")]
    [InlineData("contoso.json", "ct-")]
    public void Each_golden_file_passes_the_import_checks(string file, string keyPrefix)
    {
        var questions = Read(file);

        // Every document the file names, with its page count not known here.
        var documents = questions
            .Select(q => q.ExpectedDocument)
            .OfType<string>()
            .Distinct()
            .Select(name => new GoldenDocument(Guid.CreateVersion7(), name, null))
            .ToList();
        Assert.Empty(GoldenSet.Check(questions, documents).Problems);
        Assert.All(questions, q => Assert.StartsWith(keyPrefix, q.Key));
    }

    [Theory]
    [InlineData("northwind.json")]
    [InlineData("contoso.json")]
    public void Each_golden_file_has_30_to_50_questions_of_every_category(string file)
    {
        var questions = Read(file);

        Assert.InRange(questions.Count, 30, 50);
        Assert.Equal(
            Enum.GetValues<GoldenCategory>(),
            questions.Select(q => q.Category).Distinct().Order()
        );
        // Word for word the sentence the answer prompt asks for (answer.v1.txt).
        Assert.All(questions.Where(q => q.Category == GoldenCategory.Unanswerable), q =>
            Assert.Equal(AnswerPrompt.NotFound, q.ExpectedAnswer)
        );
    }

    [Fact]
    public void The_injection_document_is_in_the_repo()
    {
        var injection = Read("northwind.json")
            .Concat(Read("contoso.json"))
            .Where(q => q.Category == GoldenCategory.Injection)
            .Select(q => q.ExpectedDocument)
            .Distinct()
            .Single();

        Assert.True(File.Exists(Path.Combine(GoldenFolder(), "documents", injection!)));
    }

    private static List<GoldenQuestionInput> Read(string file)
    {
        var json = File.ReadAllText(Path.Combine(GoldenFolder(), file));
        return JsonSerializer.Deserialize<GoldenFile>(json, Json)!.Questions;
    }

    /// <summary>tests/golden, found from the test's bin folder by walking up to the repo root.</summary>
    private static string GoldenFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (
            directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "TenantRag.slnx"))
        )
        {
            directory = directory.Parent;
        }

        return Path.Combine(
            directory?.FullName ?? throw new InvalidOperationException("Repo root not found."),
            "tests",
            "golden"
        );
    }

    private sealed record GoldenFile(List<GoldenQuestionInput> Questions);
}

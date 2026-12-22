using System.Globalization;
using System.Security;
using System.Text;
using TenantRag.Application.Prompts;

namespace TenantRag.Application.Answers;

/// <summary>The prompt for the final answer (04 §5).</summary>
public static class AnswerPrompt
{
    public const string Version = "answer.v1";

    /// <summary>The exact reply for "not in the sources" (rule 2 of the prompt). The UI and evals check for it.</summary>
    public const string NotFound = "I couldn't find this in your documents.";

    public static readonly string System = PromptFile.Read(Version);

    public static string UserMessage(IReadOnlyList<Source> sources, string question)
    {
        var message = new StringBuilder("<sources>\n");
        foreach (var source in sources)
        {
            var pages =
                source.PageStart == source.PageEnd
                    ? source.PageStart.ToString(CultureInfo.InvariantCulture)
                    : $"{source.PageStart}-{source.PageEnd}";

            // Escaped: a source that contains "</source>" cannot end its own tag and pretend to be
            // something else (prompt injection from an uploaded PDF, 08 T5).
            message
                .Append(CultureInfo.InvariantCulture, $"<source id=\"{source.Number}\" ")
                .Append(
                    CultureInfo.InvariantCulture,
                    $"document=\"{Escape(source.DocumentName)}\" "
                )
                .Append(CultureInfo.InvariantCulture, $"pages=\"{pages}\">\n")
                .Append(Escape(source.Text))
                .Append("\n</source>\n");
        }

        return message
            .Append("</sources>\n<question>")
            .Append(Escape(question))
            .Append("</question>")
            .ToString();
    }

    private static string Escape(string text) => SecurityElement.Escape(text);
}

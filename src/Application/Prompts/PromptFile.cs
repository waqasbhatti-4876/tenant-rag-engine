namespace TenantRag.Application.Prompts;

/// <summary>
/// Prompts are versioned text files in this folder. To change one, add a new version (route.v2.txt):
/// eval results can then be compared between versions (04 §9).
/// </summary>
public static class PromptFile
{
    public static string Read(string name)
    {
        using var stream = typeof(PromptFile).Assembly.GetManifestResourceStream($"{name}.txt")
            ?? throw new InvalidOperationException($"Prompt '{name}.txt' not found.");

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

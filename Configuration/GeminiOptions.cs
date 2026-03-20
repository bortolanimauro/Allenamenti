namespace TestGemini.Configuration;

public sealed class GeminiOptions
{
    public const string SectionName = "Gemini";

    public string? ApiKey { get; set; }

    public string Model { get; set; } = "gemini-2.5-flash";

    public string LocalStoreFolder { get; set; } = "App_Data/knowledge-base";

    public int MaxDocumentsPerRequest { get; set; } = 12;

    public int MaxFileSizeMb { get; set; } = 50;

    public string[] AllowedExtensions { get; set; } =
    [
        ".pdf",
        ".txt",
        ".md",
        ".html",
        ".htm",
        ".csv",
        ".json",
        ".xml",
        ".rtf"
    ];
}

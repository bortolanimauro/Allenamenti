namespace TestGemini.Data;

public sealed class CoachSettings
{
    public string CoachId { get; set; } = "";
    public ApplicationUser Coach { get; set; } = null!;
    public string GeminiApiKey { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

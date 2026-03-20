namespace TestGemini.Data;

public sealed class Exercise
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public ExerciseCategory Category { get; set; } = null!;

    public string Code { get; set; } = "";                // e.g. "01", "SPT 1"
    public string Title { get; set; } = "";               // short description
    public int MinArrows { get; set; }
    public string ExtendedDescription { get; set; } = ""; // from <DESC>...</DESC>
    public int SortOrder { get; set; }

    /// <summary>
    /// Difficulty score assigned by AI (1.0–10.0). Null = not yet scored.
    /// Used by the local exercise picker to match AI-requested score ranges.
    /// </summary>
    public decimal? DifficultyScore { get; set; }

    public ICollection<ExerciseMedia> Media { get; set; } = [];
}

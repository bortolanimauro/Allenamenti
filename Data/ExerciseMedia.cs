namespace TestGemini.Data;

public sealed class ExerciseMedia
{
    public int Id { get; set; }
    public int ExerciseId { get; set; }
    public Exercise Exercise { get; set; } = null!;

    public string MediaType { get; set; } = "photo"; // "photo" | "video"
    public string FileName { get; set; } = "";        // stored under wwwroot/uploads/exercises/{ExerciseId}/
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

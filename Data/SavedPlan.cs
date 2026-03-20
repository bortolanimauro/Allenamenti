namespace TestGemini.Data;

public sealed class SavedPlan
{
    public int Id { get; set; }
    public string CoachId { get; set; } = "";
    public ApplicationUser Coach { get; set; } = null!;
    public string Title { get; set; } = "";
    public string PlanJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
namespace TestGemini.Data;

public sealed class PublishedPlan
{
    public int Id { get; set; }
    public string CoachId { get; set; } = "";
    public ApplicationUser Coach { get; set; } = null!;
    public string AthleteId { get; set; } = "";
    public ApplicationUser Athlete { get; set; } = null!;
    public string Title { get; set; } = "";
    public string PlanJson { get; set; } = "[]";
    public DateTime PublishedAt { get; set; } = DateTime.UtcNow;
    public bool IsActive { get; set; } = true;
}

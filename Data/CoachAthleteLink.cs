namespace TestGemini.Data;

public sealed class CoachAthleteLink
{
    public int Id { get; set; }
    public string CoachId { get; set; } = "";
    public ApplicationUser Coach { get; set; } = null!;
    public string AthleteId { get; set; } = "";
    public ApplicationUser Athlete { get; set; } = null!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

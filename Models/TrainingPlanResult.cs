namespace TestGemini.Models;

public sealed class TrainingPlanResult
{
    public required string Model { get; set; }

    public required string RawAnswer { get; set; }

    public required IReadOnlyList<TrainingSessionPlanRow> Sessions { get; set; }

    public required IReadOnlyList<StoredDocument> Sources { get; set; }

    public DateTimeOffset RequestedAtUtc { get; set; }
}

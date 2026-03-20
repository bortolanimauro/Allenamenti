namespace TestGemini.Models;

public sealed class GroundedChatResult
{
    public required string Answer { get; set; }

    public required string Model { get; set; }

    public required IReadOnlyList<StoredDocument> Documents { get; set; }

    public DateTimeOffset RequestedAtUtc { get; set; }
}

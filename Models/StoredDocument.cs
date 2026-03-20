namespace TestGemini.Models;

public sealed class StoredDocument
{
    public required string Id { get; set; }

    public required string OriginalFileName { get; set; }

    public required string StoredFileName { get; set; }

    public required string MimeType { get; set; }

    public required long SizeBytes { get; set; }

    public DateTimeOffset UploadedAtUtc { get; set; }
}

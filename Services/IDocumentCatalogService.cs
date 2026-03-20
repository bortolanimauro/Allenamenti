using TestGemini.Models;

namespace TestGemini.Services;

public interface IDocumentCatalogService
{
    IReadOnlyCollection<string> AllowedExtensions { get; }

    long MaxFileSizeBytes { get; }

    string GetSourceFolderPath();

    Task SeedFromSourceFolderAsync(CancellationToken cancellationToken = default);

    Task<StoredDocument> ImportSourceAsync(Stream stream, string fileName, string? contentType, long size, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StoredDocument>> ListAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StoredDocument>> GetByIdsAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default);

    Task<StoredDocument> SaveAsync(Stream stream, string fileName, string? contentType, long size, CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);

    string GetStoragePath(StoredDocument document);
}

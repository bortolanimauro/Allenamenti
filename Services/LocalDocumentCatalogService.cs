using System.Text.Json;
using Microsoft.Extensions.Options;
using TestGemini.Configuration;
using TestGemini.Models;

namespace TestGemini.Services;

public sealed class LocalDocumentCatalogService : IDocumentCatalogService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string storeRoot;
    private readonly string sourceRoot;
    private readonly HashSet<string> allowedExtensions;
    private readonly IReadOnlyDictionary<string, string> mimeTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".txt"] = "text/plain",
        [".md"] = "text/markdown",
        [".html"] = "text/html",
        [".htm"] = "text/html",
        [".csv"] = "text/csv",
        [".json"] = "application/json",
        [".xml"] = "application/xml",
        [".rtf"] = "application/rtf"
    };

    private readonly IWebHostEnvironment environment;

    public LocalDocumentCatalogService(IWebHostEnvironment environment, IOptions<GeminiOptions> options)
    {
        this.environment = environment;
        var currentOptions = options.Value;
        allowedExtensions = currentOptions.AllowedExtensions
            .Select(extension => extension.StartsWith('.') ? extension : $".{extension}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        MaxFileSizeBytes = currentOptions.MaxFileSizeMb * 1024L * 1024L;
        storeRoot = Path.Combine(environment.ContentRootPath, currentOptions.LocalStoreFolder);
        sourceRoot = Path.Combine(environment.ContentRootPath, "App_Data", "source-documents");
        Directory.CreateDirectory(storeRoot);
        Directory.CreateDirectory(sourceRoot);
    }

    public IReadOnlyCollection<string> AllowedExtensions => allowedExtensions.OrderBy(extension => extension).ToArray();

    public long MaxFileSizeBytes { get; }

    public string GetSourceFolderPath() => sourceRoot;

    public async Task SeedFromSourceFolderAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(sourceRoot))
        {
            Directory.CreateDirectory(sourceRoot);
            return;
        }

        var existingDocs = await ListAsync(cancellationToken);
        var existingFileNames = new HashSet<string>(existingDocs.Select(d => d.OriginalFileName), StringComparer.OrdinalIgnoreCase);

        foreach (var filePath in Directory.EnumerateFiles(sourceRoot))
        {
            var fileName = Path.GetFileName(filePath);
            var extension = Path.GetExtension(fileName);

            if (!allowedExtensions.Contains(extension))
                continue;

            if (existingFileNames.Contains(fileName))
                continue;

            try
            {
                await using var stream = File.OpenRead(filePath);
                var fileInfo = new FileInfo(filePath);
                await SaveAsync(stream, fileName, null, fileInfo.Length, cancellationToken);
            }
            catch
            {
                // Log error but continue seeding other files
            }
        }
    }

    public async Task<StoredDocument> ImportSourceAsync(Stream stream, string fileName, string? contentType, long size, CancellationToken cancellationToken = default)
    {
        var safeFileName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeFileName))
        {
            throw new InvalidOperationException("Nome file non valido.");
        }

        var extension = Path.GetExtension(safeFileName);
        if (string.IsNullOrWhiteSpace(extension) || !allowedExtensions.Contains(extension))
        {
            throw new InvalidOperationException($"Formato non supportato. Estensioni consentite: {string.Join(", ", AllowedExtensions)}.");
        }

        Directory.CreateDirectory(sourceRoot);

        var sourcePath = BuildUniqueSourcePath(safeFileName);
        await using (var sourceStream = new FileStream(sourcePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await stream.CopyToAsync(sourceStream, cancellationToken);
        }

        var existing = (await ListAsync(cancellationToken))
            .Where(document => document.OriginalFileName.Equals(safeFileName, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (var existingDocument in existing)
        {
            await DeleteAsync(existingDocument.Id, cancellationToken);
        }

        await using var importedStream = File.OpenRead(sourcePath);
        var fileInfo = new FileInfo(sourcePath);
        return await SaveAsync(importedStream, safeFileName, contentType, fileInfo.Length, cancellationToken);
    }

    public async Task<IReadOnlyList<StoredDocument>> ListAsync(CancellationToken cancellationToken = default)
    {
        var documents = new List<StoredDocument>();

        foreach (var metadataPath in Directory.EnumerateFiles(storeRoot, "*.json", SearchOption.TopDirectoryOnly))
        {
            await using var stream = File.OpenRead(metadataPath);
            var document = await JsonSerializer.DeserializeAsync<StoredDocument>(stream, JsonOptions, cancellationToken);
            if (document is not null)
            {
                documents.Add(document);
            }
        }

        return documents
            .OrderByDescending(document => document.UploadedAtUtc)
            .ToArray();
    }

    public async Task<IReadOnlyList<StoredDocument>> GetByIdsAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default)
    {
        var requestedIds = ids
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (requestedIds.Count == 0)
        {
            return Array.Empty<StoredDocument>();
        }

        var documents = await ListAsync(cancellationToken);
        return documents.Where(document => requestedIds.Contains(document.Id)).ToArray();
    }

    public async Task<StoredDocument> SaveAsync(Stream stream, string fileName, string? contentType, long size, CancellationToken cancellationToken = default)
    {
        if (size <= 0)
        {
            throw new InvalidOperationException("Il file selezionato è vuoto.");
        }

        if (size > MaxFileSizeBytes)
        {
            throw new InvalidOperationException($"Il file supera il limite consentito di {MaxFileSizeBytes / 1024 / 1024} MB.");
        }

        var safeFileName = Path.GetFileName(fileName);
        var extension = Path.GetExtension(safeFileName);
        if (string.IsNullOrWhiteSpace(extension) || !allowedExtensions.Contains(extension))
        {
            throw new InvalidOperationException($"Formato non supportato. Estensioni consentite: {string.Join(", ", AllowedExtensions)}.");
        }

        var documentId = Guid.NewGuid().ToString("N");
        var storedFileName = $"{documentId}{extension.ToLowerInvariant()}";
        var filePath = Path.Combine(storeRoot, storedFileName);
        var metadataPath = Path.Combine(storeRoot, $"{documentId}.json");

        await using (var fileStream = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await stream.CopyToAsync(fileStream, cancellationToken);
        }

        var resolvedMimeType = ResolveMimeType(extension, contentType);
        var document = new StoredDocument
        {
            Id = documentId,
            OriginalFileName = safeFileName,
            StoredFileName = storedFileName,
            MimeType = resolvedMimeType,
            SizeBytes = size,
            UploadedAtUtc = DateTimeOffset.UtcNow
        };

        await using var metadataStream = new FileStream(metadataPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await JsonSerializer.SerializeAsync(metadataStream, document, JsonOptions, cancellationToken);

        return document;
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var documents = await GetByIdsAsync([id], cancellationToken);
        var document = documents.SingleOrDefault();
        if (document is null)
        {
            return;
        }

        var filePath = GetStoragePath(document);
        var metadataPath = Path.Combine(storeRoot, $"{document.Id}.json");

        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }

        if (File.Exists(metadataPath))
        {
            File.Delete(metadataPath);
        }
    }

    public string GetStoragePath(StoredDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Path.Combine(storeRoot, document.StoredFileName);
    }

    private string ResolveMimeType(string extension, string? contentType)
    {
        if (!string.IsNullOrWhiteSpace(contentType) && contentType != "application/octet-stream")
        {
            return contentType;
        }

        return mimeTypes.TryGetValue(extension, out var mimeType)
            ? mimeType
            : "application/octet-stream";
    }

    private string BuildUniqueSourcePath(string fileName)
    {
        var nameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var candidate = Path.Combine(sourceRoot, fileName);
        var suffix = 1;

        while (File.Exists(candidate))
        {
            candidate = Path.Combine(sourceRoot, $"{nameWithoutExtension}_{suffix}{extension}");
            suffix++;
        }

        return candidate;
    }
}

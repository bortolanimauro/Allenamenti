using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.Extensions.Options;
using TestGemini.Configuration;
using TestGemini.Models;

namespace TestGemini.Services;

public sealed class GeminiGroundedChatService : IGeminiGroundedChatService
{
    private readonly IDocumentCatalogService documentCatalogService;
    private readonly GeminiOptions options;
    private readonly ILogger<GeminiGroundedChatService> logger;
    private readonly string summaryRoot;
    private readonly SemaphoreSlim summarySemaphore = new(1, 1);

    public GeminiGroundedChatService(
        IDocumentCatalogService documentCatalogService,
        IOptions<GeminiOptions> options,
        IWebHostEnvironment environment,
        ILogger<GeminiGroundedChatService> logger)
    {
        this.documentCatalogService = documentCatalogService;
        this.options = options.Value;
        this.logger = logger;
        summaryRoot = Path.Combine(environment.ContentRootPath, "App_Data", "knowledge-summaries");
        Directory.CreateDirectory(summaryRoot);
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.ApiKey);

    public string Model => options.Model;

    public async Task WarmupSummariesAsync(IReadOnlyCollection<string> documentIds, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("Configura prima Gemini:ApiKey tramite user-secrets o variabili d'ambiente.");
        }

        if (documentIds.Count == 0)
        {
            return;
        }

        var documents = await documentCatalogService.GetByIdsAsync(documentIds, cancellationToken);
        if (documents.Count == 0)
        {
            return;
        }

        var client = new Client(apiKey: options.ApiKey!);
        _ = await GetOrCreateSummariesAsync(client, documents, cancellationToken);
    }

    public async Task<GroundedChatResult> AskAsync(string question, IReadOnlyCollection<string> documentIds, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("Configura prima Gemini:ApiKey tramite user-secrets o variabili d'ambiente.");
        }

        if (string.IsNullOrWhiteSpace(question))
        {
            throw new InvalidOperationException("Scrivi una domanda prima di inviare la richiesta.");
        }

        if (documentIds.Count == 0)
        {
            throw new InvalidOperationException("Seleziona almeno un documento sorgente.");
        }

        if (documentIds.Count > options.MaxDocumentsPerRequest)
        {
            throw new InvalidOperationException($"Puoi interrogare al massimo {options.MaxDocumentsPerRequest} documenti per richiesta.");
        }

        var documents = await documentCatalogService.GetByIdsAsync(documentIds, cancellationToken);
        if (documents.Count == 0)
        {
            throw new InvalidOperationException("I documenti selezionati non sono disponibili nello storage locale.");
        }

        if (documents.Count != documentIds.Distinct(StringComparer.OrdinalIgnoreCase).Count())
        {
            throw new InvalidOperationException("Alcuni documenti selezionati non sono più disponibili. Ricarica la pagina e riprova.");
        }

        var client = new Client(apiKey: options.ApiKey!);
        var summaries = await GetOrCreateSummariesAsync(client, documents, cancellationToken);

        try
        {
            var contents = new List<Content>
            {
                new()
                {
                    Role = "user",
                    Parts =
                    [
                        new Part
                        {
                            Text = BuildPrompt(question, summaries)
                        }
                    ]
                }
            };

            var response = await client.Models.GenerateContentAsync(
                model: options.Model,
                contents: contents,
                config: new GenerateContentConfig
                {
                    Temperature = 0.15F,
                    SystemInstruction = new Content
                    {
                        Parts =
                        [
                            new Part
                            {
                                Text = BuildSystemInstruction(summaries)
                            }
                        ]
                    }
                },
                cancellationToken: cancellationToken);

            var answer = response.Text?.Trim();
            if (string.IsNullOrWhiteSpace(answer))
            {
                throw new InvalidOperationException("Gemini non ha restituito testo utile per questa richiesta.");
            }

            return new GroundedChatResult
            {
                Answer = answer,
                Model = options.Model,
                Documents = documents,
                RequestedAtUtc = DateTimeOffset.UtcNow
            };
        }
        catch (Exception exception) when (exception is not InvalidOperationException)
        {
            logger.LogError(exception, "Gemini request failed.");
            throw new InvalidOperationException("La richiesta a Gemini è fallita. Controlla chiave API, quota e formato dei documenti selezionati.", exception);
        }
    }

    public Task<GroundedChatResult> AskAsync(string question, IReadOnlyCollection<string> documentIds, string apiKeyOverride, CancellationToken cancellationToken = default)
    {
        // Temporarily swap API key for this request if override is specified
        if (string.IsNullOrWhiteSpace(apiKeyOverride))
            return AskAsync(question, documentIds, cancellationToken);

        // Create a wrapper that uses the override key
        return AskWithKeyAsync(question, documentIds, apiKeyOverride, cancellationToken);
    }

    private async Task<GroundedChatResult> AskWithKeyAsync(string question, IReadOnlyCollection<string> documentIds, string apiKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(question))
            throw new InvalidOperationException("Scrivi una domanda prima di inviare la richiesta.");
        if (documentIds.Count == 0)
            throw new InvalidOperationException("Seleziona almeno un documento sorgente.");
        if (documentIds.Count > options.MaxDocumentsPerRequest)
            throw new InvalidOperationException($"Puoi interrogare al massimo {options.MaxDocumentsPerRequest} documenti per richiesta.");

        var documents = await documentCatalogService.GetByIdsAsync(documentIds, cancellationToken);
        if (documents.Count == 0)
            throw new InvalidOperationException("I documenti selezionati non sono disponibili.");

        var client = new Client(apiKey: apiKey);
        var summaries = await GetOrCreateSummariesAsync(client, documents, cancellationToken);

        try
        {
            var contents = new List<Content>
            {
                new()
                {
                    Role = "user",
                    Parts = [new Part { Text = BuildPrompt(question, summaries) }]
                }
            };

            var response = await client.Models.GenerateContentAsync(
                model: options.Model,
                contents: contents,
                config: new GenerateContentConfig
                {
                    Temperature = 0.15F,
                    SystemInstruction = new Content
                    {
                        Parts = [new Part { Text = BuildSystemInstruction(summaries) }]
                    }
                },
                cancellationToken: cancellationToken);

            var answer = response.Text?.Trim();
            if (string.IsNullOrWhiteSpace(answer))
                throw new InvalidOperationException("Gemini non ha restituito testo utile.");

            return new GroundedChatResult
            {
                Answer = answer,
                Model = options.Model,
                Documents = documents,
                RequestedAtUtc = DateTimeOffset.UtcNow
            };
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            logger.LogError(ex, "Gemini request (override key) failed.");
            throw new InvalidOperationException("La richiesta a Gemini è fallita. Controlla la tua chiave API.", ex);
        }
    }

    private async Task<IReadOnlyList<SourceSummary>> GetOrCreateSummariesAsync(
        Client client,
        IReadOnlyList<StoredDocument> documents,
        CancellationToken cancellationToken)
    {
        var summaries = new List<SourceSummary>();
        foreach (var document in documents)
        {
            summaries.Add(await GetOrCreateSummaryAsync(client, document, cancellationToken));
        }

        return summaries;
    }

    private async Task<SourceSummary> GetOrCreateSummaryAsync(
        Client client,
        StoredDocument document,
        CancellationToken cancellationToken)
    {
        var summaryPath = Path.Combine(summaryRoot, $"{document.Id}.summary.txt");
        if (System.IO.File.Exists(summaryPath))
        {
            var cachedSummary = await System.IO.File.ReadAllTextAsync(summaryPath, cancellationToken);
            return new SourceSummary(document.Id, document.OriginalFileName, cachedSummary);
        }

        await summarySemaphore.WaitAsync(cancellationToken);
        try
        {
            if (System.IO.File.Exists(summaryPath))
            {
                var cachedSummary = await System.IO.File.ReadAllTextAsync(summaryPath, cancellationToken);
                return new SourceSummary(document.Id, document.OriginalFileName, cachedSummary);
            }

            logger.LogInformation("Creating summary cache for source document {DocumentName}.", document.OriginalFileName);
            var summary = await CreateSummaryFromDocumentAsync(client, document, cancellationToken);
            await System.IO.File.WriteAllTextAsync(summaryPath, summary, cancellationToken);
            return new SourceSummary(document.Id, document.OriginalFileName, summary);
        }
        finally
        {
            summarySemaphore.Release();
        }
    }

    private async Task<string> CreateSummaryFromDocumentAsync(
        Client client,
        StoredDocument document,
        CancellationToken cancellationToken)
    {
        var localPath = documentCatalogService.GetStoragePath(document);
        var uploadedFile = await client.Files.UploadAsync(filePath: localPath, cancellationToken: cancellationToken);

        try
        {
            var activeFile = await WaitUntilActiveAsync(client, uploadedFile, cancellationToken);
            var summaryResponse = await client.Models.GenerateContentAsync(
                model: options.Model,
                contents:
                [
                    new Content
                    {
                        Role = "user",
                        Parts =
                        [
                            new Part
                            {
                                FileData = new FileData
                                {
                                    FileUri = activeFile.Uri,
                                    MimeType = activeFile.MimeType
                                }
                            },
                            new Part
                            {
                                Text = """
Sei un esperto di metodologia dell'allenamento nel tiro con l'arco.
Leggi il documento allegato e produci una sintesi tecnica operativa, utile per generare programmi di allenamento.

Vincoli:
- Italiano.
- Massimo 4500 caratteri.
- Evidenzia: principi, progressioni, periodizzazione, gestione carico/scarico, esempi pratici di esercizi.
- Non usare markdown complesso.
"""
                            }
                        ]
                    }
                ],
                config: new GenerateContentConfig
                {
                    Temperature = 0.1F
                },
                cancellationToken: cancellationToken);

            var summary = summaryResponse.Text?.Trim();
            if (string.IsNullOrWhiteSpace(summary))
            {
                throw new InvalidOperationException($"Gemini non ha restituito una sintesi per il documento {document.OriginalFileName}.");
            }

            return summary.Length <= 4500
                ? summary
                : summary[..4500];
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(uploadedFile.Name))
            {
                try
                {
                    await client.Files.DeleteAsync(name: uploadedFile.Name, cancellationToken: cancellationToken);
                }
                catch (Exception deleteException)
                {
                    logger.LogWarning(deleteException, "Unable to delete temporary Gemini file {FileName}.", uploadedFile.Name);
                }
            }
        }
    }

    private static string BuildPrompt(string question, IReadOnlyList<SourceSummary> summaries)
    {
        var sourceList = string.Join(", ", summaries.Select(summary => summary.FileName));
        var summariesBlock = string.Join(
            System.Environment.NewLine + System.Environment.NewLine,
            summaries.Select(summary => $"[Fonte: {summary.FileName}]\n{summary.Summary}"));

        return $"""
Contesto tecnico sintetizzato dalle fonti:
{summariesBlock}

Richiesta utente:
{question.Trim()}

Fonti autorizzate:
{sourceList}

Rispondi in italiano. Usa solo il contenuto presente nei file allegati.
""";
    }

    private static string BuildSystemInstruction(IReadOnlyList<SourceSummary> summaries)
    {
        var sourceList = string.Join(", ", summaries.Select(summary => summary.FileName));
        return $"""
Sei un assistente documentale per un'app Blazor.
Devi rispondere esclusivamente usando le fonti sintetizzate fornite a runtime.
Non usare conoscenza esterna, memoria del modello o deduzioni non supportate dalle fonti.
Se la risposta non è esplicitamente presente o verificabile nei documenti, rispondi esattamente: "La risposta non è contenuta nei documenti forniti."
Quando fornisci una risposta utile, cita sempre almeno un nome file tra parentesi quadre, usando solo questi nomi: {sourceList}.
Non inventare pagine, paragrafi o fonti non allegate.
""";
    }

    private async Task<Google.GenAI.Types.File> WaitUntilActiveAsync(Client client, Google.GenAI.Types.File uploadedFile, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(uploadedFile.Name))
        {
            throw new InvalidOperationException("Gemini Files API non ha restituito un identificativo file valido.");
        }

        var currentFile = uploadedFile;
        var attempts = 0;
        const int maxAttempts = 60;

        while (currentFile.State != FileState.Active && attempts < maxAttempts)
        {
            if (currentFile.State == FileState.Failed)
            {
                throw new InvalidOperationException($"Elaborazione del file fallita per {uploadedFile.DisplayName ?? uploadedFile.Name}.");
            }

            attempts++;
            if (attempts % 5 == 0)
            {
                logger.LogInformation("File {FileName} still processing on Gemini (attempt {Attempt}/{MaxAttempts}, state: {State}).", uploadedFile.DisplayName ?? uploadedFile.Name, attempts, maxAttempts, currentFile.State);
            }

            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            currentFile = await client.Files.GetAsync(name: uploadedFile.Name, cancellationToken: cancellationToken);
        }

        if (currentFile.State != FileState.Active)
        {
            throw new InvalidOperationException($"Il file {uploadedFile.DisplayName ?? uploadedFile.Name} non è diventato attivo su Gemini in tempo utile.");
        }

        return currentFile;
    }

    private sealed record SourceSummary(string DocumentId, string FileName, string Summary);
}

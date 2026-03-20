using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TestGemini.Configuration;
using TestGemini.Data;

namespace TestGemini.Services;

public interface IExerciseScoringService
{
    /// <summary>
    /// Asks Gemini to assign a DifficultyScore (1.0–10.0) to every exercise
    /// in the DB that doesn't have one yet (or to all exercises if force=true).
    /// Returns the number of exercises updated.
    /// </summary>
    Task<int> ScoreExercisesAsync(bool forceRescoreAll = false, string? apiKeyOverride = null, CancellationToken cancellationToken = default);
}

public sealed class ExerciseScoringService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    IOptions<GeminiOptions> geminiOptions,
    ILogger<ExerciseScoringService> logger) : IExerciseScoringService
{
    private readonly GeminiOptions options = geminiOptions.Value;

    public async Task<int> ScoreExercisesAsync(bool forceRescoreAll = false, string? apiKeyOverride = null, CancellationToken cancellationToken = default)
    {
        var apiKey = string.IsNullOrWhiteSpace(apiKeyOverride) ? options.ApiKey : apiKeyOverride;
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Chiave API Gemini non configurata.");

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var query = db.Exercises.Include(e => e.Category).AsQueryable();
        if (!forceRescoreAll)
            query = query.Where(e => e.DifficultyScore == null);

        var exercises = await query
            .OrderBy(e => e.CategoryId)
            .ThenBy(e => e.SortOrder)
            .ToListAsync(cancellationToken);

        if (exercises.Count == 0)
            return 0;

        var prompt = BuildScoringPrompt(exercises);

        var client = new Client(apiKey: apiKey);
        string rawAnswer;
        try
        {
            var response = await client.Models.GenerateContentAsync(
                model: options.Model,
                contents: [new Content { Role = "user", Parts = [new Part { Text = prompt }] }],
                config: new GenerateContentConfig { Temperature = 0.1F },
                cancellationToken: cancellationToken);

            rawAnswer = response.Text?.Trim() ?? string.Empty;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Gemini scoring request failed.");
            throw new InvalidOperationException("La richiesta di catalogazione a Gemini è fallita.", ex);
        }

        var scores = ParseScores(rawAnswer);
        if (scores.Count == 0)
            throw new InvalidOperationException("Gemini non ha restituito punteggi validi. Riprova.");

        var updated = 0;
        foreach (var exercise in exercises)
        {
            if (scores.TryGetValue(exercise.Id, out var score))
            {
                exercise.DifficultyScore = Math.Clamp(score, 1.0m, 10.0m);
                updated++;
            }
        }

        if (updated > 0)
            await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Scored {Updated}/{Total} exercises.", updated, exercises.Count);
        return updated;
    }

    private static string BuildScoringPrompt(IReadOnlyList<Exercise> exercises)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Sei un esperto di preparazione atletica nel tiro con l'arco.");
        sb.AppendLine("Devi assegnare un punteggio di difficoltà (DifficultyScore) a ciascun esercizio.");
        sb.AppendLine();
        sb.AppendLine("Criteri di punteggio (scala 1.0–10.0, con un decimale):");
        sb.AppendLine("- 1.0–3.0: esercizio semplice, adatto a principianti, basso impegno fisico e tecnico");
        sb.AppendLine("- 3.1–5.0: esercizio di livello intermedio-basso, richiede basi tecniche");
        sb.AppendLine("- 5.1–7.0: esercizio di livello intermedio-alto, richiede buona tecnica e condizione fisica");
        sb.AppendLine("- 7.1–9.0: esercizio avanzato, alto carico fisico o complessità tecnica elevata");
        sb.AppendLine("- 9.1–10.0: esercizio da atleta d'elite, massima intensità o complessità");
        sb.AppendLine();
        sb.AppendLine("Elenco esercizi da valutare (formato: ID|Categoria|Codice|Titolo|Descrizione):");

        foreach (var ex in exercises)
        {
            var desc = string.IsNullOrWhiteSpace(ex.ExtendedDescription) ? ex.Title : ex.ExtendedDescription;
            // Truncate long descriptions to keep prompt manageable
            if (desc.Length > 300)
                desc = desc[..300] + "...";
            sb.AppendLine($"{ex.Id}|{ex.Category?.Name ?? ex.CategoryId.ToString()}|{ex.Code}|{ex.Title}|{desc}");
        }

        sb.AppendLine();
        sb.AppendLine("Formato di risposta obbligatorio:");
        sb.AppendLine("- Una riga per esercizio: ID;Score");
        sb.AppendLine("- Score come numero decimale con un solo decimale (es. 4.5)");
        sb.AppendLine("- Nessun testo aggiuntivo, nessun markdown, solo le righe ID;Score");
        sb.AppendLine("- Includi TUTTI gli esercizi ricevuti");

        return sb.ToString();
    }

    private static Dictionary<int, decimal> ParseScores(string rawAnswer)
    {
        var result = new Dictionary<int, decimal>();
        var lines = rawAnswer.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            // Skip header or empty lines
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith("ID", StringComparison.OrdinalIgnoreCase))
                continue;

            var parts = trimmed.Split(';');
            if (parts.Length < 2)
                continue;

            if (!int.TryParse(parts[0].Trim(), out var id))
                continue;

            var scoreStr = parts[1].Trim().Replace(',', '.');
            if (!decimal.TryParse(scoreStr, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var score))
                continue;

            result[id] = score;
        }

        return result;
    }
}

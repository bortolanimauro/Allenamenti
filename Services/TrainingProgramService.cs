using System.Globalization;
using System.Text.RegularExpressions;
using TestGemini.Models;

namespace TestGemini.Services;

public sealed class TrainingProgramService : ITrainingProgramService
{
    private readonly IDocumentCatalogService documentCatalogService;
    private readonly IGeminiGroundedChatService geminiGroundedChatService;
    private readonly IExercisePickerService exercisePicker;

    // Category slugs for the three training components
    private const string SlugForce = "FORZA";
    private const string SlugBalance = "EQUILIBRIO";
    private const string SlugObjective = "COORDINAZIONE";

    public TrainingProgramService(
        IDocumentCatalogService documentCatalogService,
        IGeminiGroundedChatService geminiGroundedChatService,
        IExercisePickerService exercisePicker)
    {
        this.documentCatalogService = documentCatalogService;
        this.geminiGroundedChatService = geminiGroundedChatService;
        this.exercisePicker = exercisePicker;
    }

    public async Task<TrainingPlanResult> GenerateAsync(TrainingProgramRequest request, string? apiKeyOverride = null, CancellationToken cancellationToken = default)
    {
        ValidateRequest(request);

        var sources = await documentCatalogService.ListAsync(cancellationToken);
        if (sources.Count == 0)
        {
            throw new InvalidOperationException("Nessun documento sorgente disponibile. Inserisci le fonti in App_Data/source-documents.");
        }

        var basePrompt = string.IsNullOrWhiteSpace(request.PromptOverride)
            ? BuildPrompt(request, sources)
            : request.PromptOverride.Trim();

        string? lastValidationError = null;
        GroundedChatResult? response = null;
        List<TrainingSessionPlanRow> parsedRows = [];

        // Primo tentativo + un retry automatico guidato se il piano non rispetta i vincoli.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var prompt = attempt == 1
                ? basePrompt
                : BuildCorrectionPrompt(basePrompt, lastValidationError ?? "Violazione vincoli sul piano.");

            response = string.IsNullOrWhiteSpace(apiKeyOverride)
                ? await geminiGroundedChatService.AskAsync(
                    question: prompt,
                    documentIds: sources.Select(source => source.Id).ToArray(),
                    cancellationToken: cancellationToken)
                : await geminiGroundedChatService.AskAsync(
                    question: prompt,
                    documentIds: sources.Select(source => source.Id).ToArray(),
                    apiKeyOverride: apiKeyOverride,
                    cancellationToken: cancellationToken);

            parsedRows = ParseCsvRows(response.Answer);
            if (parsedRows.Count == 0)
            {
                lastValidationError = "Gemini non ha restituito una tabella CSV valida.";
                continue;
            }

            lastValidationError = ValidateGeneratedPlan(parsedRows, request);
            if (string.IsNullOrWhiteSpace(lastValidationError))
            {
                break;
            }
        }

        if (response is null || parsedRows.Count == 0)
        {
            throw new InvalidOperationException("Gemini non ha restituito una tabella valida. Riprova o riduci il numero di vincoli.");
        }

        if (!string.IsNullOrWhiteSpace(lastValidationError))
        {
            throw new InvalidOperationException($"Il piano generato non rispetta i vincoli richiesti ({lastValidationError}). Riprova con vincoli meno ambigui o aggiungi fonti piu specifiche.");
        }

        // Assign exercises locally from the DB using score ranges returned by AI
        await AssignExercisesAsync(parsedRows, cancellationToken);

        return new TrainingPlanResult
        {
            Model = response.Model,
            RawAnswer = response.Answer,
            Sessions = parsedRows,
            Sources = response.Documents,
            RequestedAtUtc = response.RequestedAtUtc
        };
    }

    private async Task AssignExercisesAsync(List<TrainingSessionPlanRow> rows, CancellationToken cancellationToken)
    {
        // Track recently used IDs per category to reduce repetitions
        var usedForce = new List<int>();
        var usedBalance = new List<int>();
        var usedGoal = new List<int>();

        foreach (var row in rows)
        {
            // Use a sliding window: remember the last 6 picks per category
            const int window = 6;

            var forceEx = await exercisePicker.PickAsync(SlugForce, row.ForceScoreMin, row.ForceScoreMax, usedForce, cancellationToken)
                       ?? await exercisePicker.PickFallbackAsync(SlugForce, row.ForceScoreMin, row.ForceScoreMax, usedForce, cancellationToken);

            var balanceEx = await exercisePicker.PickAsync(SlugBalance, row.BalanceScoreMin, row.BalanceScoreMax, usedBalance, cancellationToken)
                         ?? await exercisePicker.PickFallbackAsync(SlugBalance, row.BalanceScoreMin, row.BalanceScoreMax, usedBalance, cancellationToken);

            var goalEx = await exercisePicker.PickAsync(SlugObjective, row.GoalScoreMin, row.GoalScoreMax, usedGoal, cancellationToken)
                      ?? await exercisePicker.PickFallbackAsync(SlugObjective, row.GoalScoreMin, row.GoalScoreMax, usedGoal, cancellationToken);

            if (forceEx is not null)
            {
                row.StrengthExerciseId = forceEx.Id;
                AddWithWindow(usedForce, forceEx.Id, window);
            }

            if (balanceEx is not null)
            {
                row.BalanceExerciseId = balanceEx.Id;
                AddWithWindow(usedBalance, balanceEx.Id, window);
            }

            if (goalEx is not null)
            {
                row.ObjectiveExerciseId = goalEx.Id;
                AddWithWindow(usedGoal, goalEx.Id, window);
            }
        }
    }

    private static void AddWithWindow(List<int> list, int id, int window)
    {
        list.Add(id);
        if (list.Count > window)
            list.RemoveAt(0);
    }

    public async Task<string> BuildPromptPreviewAsync(TrainingProgramRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRequest(request);
        var sources = await documentCatalogService.ListAsync(cancellationToken);
        return BuildPrompt(request, sources);
    }

    private static void ValidateRequest(TrainingProgramRequest request)
    {
        if (request.StartDate >= request.EndDate)
        {
            throw new InvalidOperationException("La data di fine deve essere successiva alla data di inizio.");
        }

        if (request.SessionsPerWeek is < 1 or > 7)
        {
            throw new InvalidOperationException("Le sessioni settimanali devono essere comprese tra 1 e 7.");
        }

        if (request.StartArrows <= 0 || request.EndArrows <= 0)
        {
            throw new InvalidOperationException("Le frecce di partenza e arrivo devono essere positive.");
        }

        if (request.EndArrows < request.StartArrows)
        {
            throw new InvalidOperationException("Le frecce di arrivo non possono essere inferiori alle frecce di partenza.");
        }

        if (request.MesoCycles <= 0)
        {
            throw new InvalidOperationException("Il numero di mesocicli deve essere almeno 1.");
        }

        if (request.MicroCyclesPerMeso <= 0)
        {
            throw new InvalidOperationException("Il numero di microcicli per mesociclo deve essere almeno 1.");
        }

        ValidateDistribution(request);
    }

    private static void ValidateDistribution(TrainingProgramRequest request)
    {
        switch (request.DistributionMode)
        {
            case ArrowDistributionMode.SourceDriven:
                return;

            case ArrowDistributionMode.FixedPercentages:
                ValidatePercentageSet(
                    "Ripartizione fissa",
                    request.FixedForcePercentage,
                    request.FixedBalancePercentage,
                    request.FixedObjectivePercentage);
                return;

            case ArrowDistributionMode.PhasePercentages:
                ValidatePercentageSet(
                    "Fase iniziale",
                    request.InitialPhaseForcePercentage,
                    request.InitialPhaseBalancePercentage,
                    request.InitialPhaseObjectivePercentage);
                ValidatePercentageSet(
                    "Fase centrale",
                    request.CentralPhaseForcePercentage,
                    request.CentralPhaseBalancePercentage,
                    request.CentralPhaseObjectivePercentage);
                ValidatePercentageSet(
                    "Fase finale",
                    request.FinalPhaseForcePercentage,
                    request.FinalPhaseBalancePercentage,
                    request.FinalPhaseObjectivePercentage);
                return;

            default:
                throw new InvalidOperationException("Modalita di distribuzione frecce non supportata.");
        }
    }

    private static void ValidatePercentageSet(string label, int force, int balance, int objective)
    {
        ValidatePercentage($"{label} - forza", force);
        ValidatePercentage($"{label} - equilibrio", balance);
        ValidatePercentage($"{label} - obiettivo", objective);

        if (force + balance + objective != 100)
        {
            throw new InvalidOperationException($"{label}: la somma delle percentuali forza/equilibrio/obiettivo deve essere 100.");
        }
    }

    private static void ValidatePercentage(string label, int value)
    {
        if (value is < 0 or > 100)
        {
            throw new InvalidOperationException($"{label}: il valore deve essere compreso tra 0 e 100.");
        }
    }

    private static string BuildPrompt(TrainingProgramRequest request, IReadOnlyList<StoredDocument> sources)
    {
        var competitions = request.CompetitionDates
            .Distinct()
            .OrderBy(date => date)
            .ToArray();

        var competitionBlock = competitions.Length == 0
            ? "Nessuna gara intermedia dichiarata."
            : string.Join("\n", competitions.Select((date, index) => $"- Gara {index + 1}: {date:yyyy-MM-dd}"));

        var sourceNames = string.Join(", ", sources.Select(source => source.OriginalFileName));
        var distributionBlock = BuildDistributionInstructions(request);
        var bowTypeBlock = BuildBowTypeInstructions(request);

        return $"""
Sei un coach esperto di tiro con l'arco. Devi creare un programma di allenamento personalizzato basandoti esclusivamente sulle fonti tecniche fornite dal sistema.

Vincoli utente:
- Tipo arco: {request.BowType}
- Data inizio: {request.StartDate:yyyy-MM-dd}
- Data fine: {request.EndDate:yyyy-MM-dd}
- Sessioni settimanali: {request.SessionsPerWeek}
- Frecce partenza: {request.StartArrows}
- Frecce arrivo: {request.EndArrows}
- Mesocicli: {request.MesoCycles}
- Microcicli per mesociclo: {request.MicroCyclesPerMeso}
- Gare intermedie:
{competitionBlock}

Vincoli di pianificazione obbligatori:
- Una riga per ogni sessione pianificata.
- Ogni sessione riporta frecce separate per: forza, equilibrio, obiettivo, e totale.
- Il totale frecce deve essere la somma delle tre componenti.
- Interpreta "frecce partenza/arrivo" come frecce TOTALI PER SINGOLA SESSIONE, non per settimana.
- Le prime sedute devono stare vicino al target di partenza (tolleranza max 15%).
- Le ultime sedute devono avvicinarsi al target di arrivo (tolleranza max 15%).
- Prevedi una fase di scarico pre-gara prima di ogni gara intermedia e prima della gara/fine programma.
- Progressione non lineare "a onde" coerente con i mesocicli/microcicli richiesti.
- All'interno di ogni mesociclo alterna settimane di carico e scarico tecnico.

Regole specifiche per il tipo arco:
{bowTypeBlock}

Regole di distribuzione delle frecce:
{distributionBlock}

Indicazione dei range di difficoltà esercizi:
- Per ogni sessione indica il range di difficoltà richiesto (scala 1.0–10.0) per ciascuna delle tre componenti: forza, equilibrio, obiettivo.
- Il sistema sceglierà automaticamente l'esercizio specifico dal catalogo locale in base al range indicato.
- Usa range stretti (ampiezza 1.5–2.0) per precisione, range più ampi nelle settimane di scarico.
- Scala gradualmente la difficoltà insieme al volume di frecce: range bassi nelle prime sedute, range alti nelle ultime.
- Nelle sedute di scarico (is_deload=true) usa range di difficoltà più bassi (es. 2.0–4.5).
- Nelle settimane di picco usa range alti (es. 6.5–9.0).

Formato di output obbligatorio:
- Restituisci SOLO CSV puro (senza markdown, senza testo extra, senza blocchi ```).
- Separatore: punto e virgola (;)
- Header esatto:
session_date;week_number;session_number;force_arrows;balance_arrows;objective_arrows;total_arrows;force_score_min;force_score_max;balance_score_min;balance_score_max;goal_score_min;goal_score_max;is_deload;competition_marker;notes
- session_date in formato yyyy-MM-dd.
- Score min/max come numeri decimali (es. 4.5), con punto come separatore decimale.
- is_deload con valori true/false.
- Non usare ';' nei campi testuali.

Fonti disponibili:
{sourceNames}
""";
    }

    private static string BuildBowTypeInstructions(TrainingProgramRequest request)
    {
        return request.BowType switch
        {
            BowType.Olympic => "- Usa terminologia e progressioni coerenti con arco olimpico/recurve.",
            BowType.Compound => """
- Usa solo contenuti coerenti con arco compound.
- Non proporre esercizi o istruzioni che dipendono dal clicker.
- Evita terminologia tipica esclusiva del recurve quando non applicabile.
""",
            _ => "- Usa terminologia tecnica coerente con il tipo di arco dichiarato."
        };
    }

    private static string BuildCorrectionPrompt(string basePrompt, string validationError)
    {
        return $"""
{basePrompt}

Correzione obbligatoria:
- Il precedente output non rispetta i vincoli: {validationError}
- Rigenera l'intera tabella rispettando TUTTI i vincoli numerici e di dominio.
- Restituisci solo CSV valido con l'header richiesto.
""";
    }

    private static string? ValidateGeneratedPlan(IReadOnlyList<TrainingSessionPlanRow> rows, TrainingProgramRequest request)
    {
        if (rows.Count == 0)
        {
            return "nessuna riga valida restituita";
        }

        foreach (var row in rows)
        {
            var componentsSum = row.ForceArrows + row.BalanceArrows + row.ObjectiveArrows;
            if (componentsSum != row.TotalArrows)
            {
                return $"somma componenti ({componentsSum}) diversa dal totale ({row.TotalArrows}) in data {row.SessionDate:yyyy-MM-dd}";
            }

            if (row.TotalArrows <= 0)
            {
                return $"totale frecce non positivo in data {row.SessionDate:yyyy-MM-dd}";
            }

            if (!IsValidScoreRange(row.ForceScoreMin, row.ForceScoreMax, "forza", out var forceError))
            {
                return $"{forceError} in data {row.SessionDate:yyyy-MM-dd}";
            }

            if (!IsValidScoreRange(row.BalanceScoreMin, row.BalanceScoreMax, "equilibrio", out var balanceError))
            {
                return $"{balanceError} in data {row.SessionDate:yyyy-MM-dd}";
            }

            if (!IsValidScoreRange(row.GoalScoreMin, row.GoalScoreMax, "obiettivo", out var goalError))
            {
                return $"{goalError} in data {row.SessionDate:yyyy-MM-dd}";
            }
        }

        var ordered = rows
            .OrderBy(row => row.SessionDate)
            .ThenBy(row => row.SessionNumber)
            .ToArray();

        var window = Math.Max(3, ordered.Length / 5);
        var startWindow = ordered.Take(window).ToArray();
        var endWindow = ordered.Skip(Math.Max(0, ordered.Length - window)).ToArray();

        var startAvg = startWindow.Average(row => row.TotalArrows);
        var endAvg = endWindow.Average(row => row.TotalArrows);

        var startTolerance = Math.Max(8, request.StartArrows * 0.15);
        var endTolerance = Math.Max(10, request.EndArrows * 0.15);

        if (Math.Abs(startAvg - request.StartArrows) > startTolerance)
        {
            return $"volume iniziale incoerente (media prime sedute {startAvg:0.#}, atteso circa {request.StartArrows})";
        }

        if (Math.Abs(endAvg - request.EndArrows) > endTolerance)
        {
            return $"volume finale incoerente (media ultime sedute {endAvg:0.#}, atteso circa {request.EndArrows})";
        }

        if (endAvg <= startAvg)
        {
            return "progressione carico non crescente tra inizio e fine ciclo";
        }

        if (request.BowType == BowType.Compound)
        {
            // Exercise selection is now local — no clicker text will appear in the AI output.
            // Clicker validation is no longer applicable here.
        }

        return null;
    }

    private static string BuildExerciseText(TrainingSessionPlanRow row)
    {
        return string.Join(' ',
            row.StrengthExercise,
            row.BalanceExercise,
            row.ObjectiveExercise,
            row.CompetitionMarker,
            row.Notes);
    }

    private static string BuildDistributionInstructions(TrainingProgramRequest request)
    {
        return request.DistributionMode switch
        {
            ArrowDistributionMode.SourceDriven => """
- Decidi tu la ripartizione tra forza, equilibrio e obiettivo in base alle fonti tecniche e alla fase del ciclo.
- Mantieni comunque una logica chiara e coerente tra sedute vicine.
- In fase pre-gara e nelle settimane di scarico riduci il carico totale mantenendo prevalenza del lavoro piu specifico.
""",
            ArrowDistributionMode.FixedPercentages => $$"""
- Mantieni in ogni sessione una ripartizione vicina a questi target percentuali:
    - forza: {{request.FixedForcePercentage}}%
    - equilibrio: {{request.FixedBalancePercentage}}%
    - obiettivo: {{request.FixedObjectivePercentage}}%
- Sono ammesse solo piccole variazioni dovute all'arrotondamento delle frecce e alle sedute di scarico pre-gara.
- Anche nelle sedute di scarico il totale deve scendere, ma la ripartizione deve restare riconoscibile.
""",
            ArrowDistributionMode.PhasePercentages => $$"""
- Usa una ripartizione guidata per fase del ciclo, mantenendo variazioni moderate tra una seduta e la successiva:
    - fase iniziale / costruzione: forza {{request.InitialPhaseForcePercentage}}%, equilibrio {{request.InitialPhaseBalancePercentage}}%, obiettivo {{request.InitialPhaseObjectivePercentage}}%
    - fase centrale / sviluppo: forza {{request.CentralPhaseForcePercentage}}%, equilibrio {{request.CentralPhaseBalancePercentage}}%, obiettivo {{request.CentralPhaseObjectivePercentage}}%
    - fase finale / pre-gara: forza {{request.FinalPhaseForcePercentage}}%, equilibrio {{request.FinalPhaseBalancePercentage}}%, obiettivo {{request.FinalPhaseObjectivePercentage}}%
- Considera la fase iniziale nel primo blocco del programma, la fase centrale nella parte intermedia e la fase finale nell'ultimo blocco e nelle settimane che precedono ogni gara.
- Nelle settimane di scarico riduci il totale frecce senza perdere la logica percentuale della fase corrente.
""",
            _ => throw new InvalidOperationException("Modalita di distribuzione frecce non supportata.")
        };
    }

    private static List<TrainingSessionPlanRow> ParseCsvRows(string rawAnswer)
    {
        var cleaned = CleanCsv(rawAnswer);
        var lines = cleaned
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();

        if (lines.Count == 0)
        {
            return [];
        }

        var headerIndex = lines.FindIndex(line => line.StartsWith("session_date;", StringComparison.OrdinalIgnoreCase));
        if (headerIndex < 0)
        {
            return [];
        }

        var rows = new List<TrainingSessionPlanRow>();
        foreach (var line in lines.Skip(headerIndex + 1))
        {
            var columns = line.Split(';');
            if (columns.Length < 16)
            {
                continue;
            }

            if (!DateOnly.TryParseExact(columns[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sessionDate))
            {
                continue;
            }

            if (!int.TryParse(columns[1], out var weekNumber) ||
                !int.TryParse(columns[2], out var sessionNumber) ||
                !int.TryParse(columns[3], out var forceArrows) ||
                !int.TryParse(columns[4], out var balanceArrows) ||
                !int.TryParse(columns[5], out var objectiveArrows) ||
                !int.TryParse(columns[6], out var totalArrows))
            {
                continue;
            }

            TryParseScore(columns[7], out var forceScoreMin, 1.0m);
            TryParseScore(columns[8], out var forceScoreMax, 5.0m);
            TryParseScore(columns[9], out var balanceScoreMin, 1.0m);
            TryParseScore(columns[10], out var balanceScoreMax, 5.0m);
            TryParseScore(columns[11], out var goalScoreMin, 1.0m);
            TryParseScore(columns[12], out var goalScoreMax, 5.0m);

            var (forceMin, forceMax) = NormalizeScoreRange(forceScoreMin, forceScoreMax);
            var (balanceMin, balanceMax) = NormalizeScoreRange(balanceScoreMin, balanceScoreMax);
            var (goalMin, goalMax) = NormalizeScoreRange(goalScoreMin, goalScoreMax);

            var isDeload = columns[13].Trim().Equals("true", StringComparison.OrdinalIgnoreCase)
                || columns[13].Trim().Equals("si", StringComparison.OrdinalIgnoreCase)
                || columns[13].Trim().Equals("sì", StringComparison.OrdinalIgnoreCase);

            var notes = columns.Length == 16
                ? columns[15].Trim()
                : string.Join(';', columns.Skip(15)).Trim();

            rows.Add(new TrainingSessionPlanRow
            {
                SessionDate = sessionDate,
                WeekNumber = weekNumber,
                SessionNumber = sessionNumber,
                ForceArrows = forceArrows,
                BalanceArrows = balanceArrows,
                ObjectiveArrows = objectiveArrows,
                TotalArrows = totalArrows,
                ForceScoreMin = forceMin,
                ForceScoreMax = forceMax,
                BalanceScoreMin = balanceMin,
                BalanceScoreMax = balanceMax,
                GoalScoreMin = goalMin,
                GoalScoreMax = goalMax,
                IsDeload = isDeload,
                CompetitionMarker = columns[14].Trim(),
                Notes = notes
            });
        }

        return rows
            .OrderBy(row => row.SessionDate)
            .ThenBy(row => row.SessionNumber)
            .ToList();
    }

    private static string CleanCsv(string value)
    {
        var output = value.Trim();

        if (output.StartsWith("```", StringComparison.Ordinal))
        {
            var lines = output
                .Split(new[] { '\r', '\n' }, StringSplitOptions.None)
                .Where(line => !line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                .ToArray();
            output = string.Join(Environment.NewLine, lines).Trim();
        }

        return output;
    }

    private static bool TryParseScore(string raw, out decimal value, decimal fallback)
    {
        var normalized = raw.Trim().Replace(',', '.');
        if (decimal.TryParse(normalized, System.Globalization.NumberStyles.Any,
            CultureInfo.InvariantCulture, out value))
        {
            return true;
        }
        value = fallback;
        return false;
    }

    private static (decimal min, decimal max) NormalizeScoreRange(decimal min, decimal max)
    {
        var clampedMin = Math.Clamp(min, 1.0m, 10.0m);
        var clampedMax = Math.Clamp(max, 1.0m, 10.0m);

        if (clampedMin > clampedMax)
        {
            (clampedMin, clampedMax) = (clampedMax, clampedMin);
        }

        return (clampedMin, clampedMax);
    }

    private static bool IsValidScoreRange(decimal min, decimal max, string label, out string error)
    {
        if (min < 1.0m || min > 10.0m || max < 1.0m || max > 10.0m)
        {
            error = $"range difficolta {label} fuori scala 1-10 ({min:0.0}-{max:0.0})";
            return false;
        }

        if (min > max)
        {
            error = $"range difficolta {label} invertito ({min:0.0}>{max:0.0})";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

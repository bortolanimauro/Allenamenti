using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TestGemini.Data;
using TestGemini.Models;

namespace TestGemini.Services;

public interface IProgramExerciseSyncService
{
    Task<List<TrainingSessionPlanRow>> LinkRowsAsync(IReadOnlyList<TrainingSessionPlanRow> rows, CancellationToken cancellationToken = default);
    Task<ProgramExerciseSyncResult> SyncSavedAndPublishedPlansAsync(CancellationToken cancellationToken = default);
}

public sealed record ProgramExerciseSyncResult(
    int PlansScanned,
    int CandidatePlans,
    int PlansUpdated,
    int RowsUpdated);

public sealed class ProgramExerciseSyncService(IDbContextFactory<ApplicationDbContext> dbFactory) : IProgramExerciseSyncService
{
    private const string StrengthCategorySlug = "FORZA";
    private const string BalanceCategorySlug = "EQUILIBRIO";
    private const string ObjectiveCategorySlug = "COORDINAZIONE";
    private static readonly Regex LegacyExerciseTextRegex = new(
        "\"(StrengthExercise|BalanceExercise|ObjectiveExercise)\"\\s*:\\s*\"\\s*[^\"\\s][^\"]*\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex MissingExerciseIdRegex = new(
        "\"(StrengthExerciseId|BalanceExerciseId|ObjectiveExerciseId)\"\\s*:\\s*null",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public async Task<List<TrainingSessionPlanRow>> LinkRowsAsync(IReadOnlyList<TrainingSessionPlanRow> rows, CancellationToken cancellationToken = default)
    {
        var linkedRows = rows.Select(CloneRow).ToList();

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var state = await BuildStateAsync(db, cancellationToken);

        var changed = false;
        foreach (var row in linkedRows)
        {
            changed |= await LinkRowAsync(db, state, row, cancellationToken);
        }

        if (changed)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return linkedRows;
    }

    public async Task<ProgramExerciseSyncResult> SyncSavedAndPublishedPlansAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var state = await BuildStateAsync(db, cancellationToken);

        var hasPlanUpdates = false;
        var plansScanned = 0;
        var candidatePlans = 0;
        var plansUpdated = 0;
        var rowsUpdated = 0;

        var savedPlans = await db.SavedPlans.ToListAsync(cancellationToken);
        foreach (var plan in savedPlans)
        {
            plansScanned++;
            if (!MaybeNeedsSync(plan.PlanJson))
            {
                continue;
            }

            candidatePlans++;
            var rows = DeserializeRows(plan.PlanJson);
            if (rows.Count == 0) continue;
            if (!RowsNeedRelink(rows, state)) continue;

            var changed = false;
            foreach (var row in rows)
            {
                var rowChanged = await LinkRowAsync(db, state, row, cancellationToken);
                changed |= rowChanged;
                if (rowChanged)
                {
                    rowsUpdated++;
                }
            }

            if (changed)
            {
                plan.PlanJson = JsonSerializer.Serialize(rows);
                hasPlanUpdates = true;
                plansUpdated++;
            }
        }

        var publishedPlans = await db.PublishedPlans.ToListAsync(cancellationToken);
        foreach (var plan in publishedPlans)
        {
            plansScanned++;
            if (!MaybeNeedsSync(plan.PlanJson))
            {
                continue;
            }

            candidatePlans++;
            var rows = DeserializeRows(plan.PlanJson);
            if (rows.Count == 0) continue;
            if (!RowsNeedRelink(rows, state)) continue;

            var changed = false;
            foreach (var row in rows)
            {
                var rowChanged = await LinkRowAsync(db, state, row, cancellationToken);
                changed |= rowChanged;
                if (rowChanged)
                {
                    rowsUpdated++;
                }
            }

            if (changed)
            {
                plan.PlanJson = JsonSerializer.Serialize(rows);
                hasPlanUpdates = true;
                plansUpdated++;
            }
        }

        if (hasPlanUpdates)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return new ProgramExerciseSyncResult(
            PlansScanned: plansScanned,
            CandidatePlans: candidatePlans,
            PlansUpdated: plansUpdated,
            RowsUpdated: rowsUpdated);
    }

    private static TrainingSessionPlanRow CloneRow(TrainingSessionPlanRow row)
    {
        return new TrainingSessionPlanRow
        {
            SessionDate = row.SessionDate,
            WeekNumber = row.WeekNumber,
            SessionNumber = row.SessionNumber,
            ForceArrows = row.ForceArrows,
            BalanceArrows = row.BalanceArrows,
            ObjectiveArrows = row.ObjectiveArrows,
            TotalArrows = row.TotalArrows,
            ForceScoreMin = row.ForceScoreMin,
            ForceScoreMax = row.ForceScoreMax,
            BalanceScoreMin = row.BalanceScoreMin,
            BalanceScoreMax = row.BalanceScoreMax,
            GoalScoreMin = row.GoalScoreMin,
            GoalScoreMax = row.GoalScoreMax,
            StrengthExercise = row.StrengthExercise,
            StrengthExerciseId = row.StrengthExerciseId,
            BalanceExercise = row.BalanceExercise,
            BalanceExerciseId = row.BalanceExerciseId,
            ObjectiveExercise = row.ObjectiveExercise,
            ObjectiveExerciseId = row.ObjectiveExerciseId,
            IsDeload = row.IsDeload,
            CompetitionMarker = row.CompetitionMarker,
            Notes = row.Notes
        };
    }

    private async Task<bool> LinkRowAsync(ApplicationDbContext db, LinkState state, TrainingSessionPlanRow row, CancellationToken cancellationToken)
    {
        var changed = false;

        var strength = await ResolveExerciseAsync(
            db,
            state,
            row.StrengthExerciseId,
            row.StrengthExercise,
            row.ForceArrows,
            StrengthCategorySlug,
            cancellationToken);

        if (strength is not null)
        {
            if (row.StrengthExerciseId != strength.Id)
            {
                row.StrengthExerciseId = strength.Id;
                changed = true;
            }
        }
        else if (row.StrengthExerciseId.HasValue && !state.ExercisesById.ContainsKey(row.StrengthExerciseId.Value))
        {
            row.StrengthExerciseId = null;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(row.StrengthExercise))
        {
            row.StrengthExercise = string.Empty;
            changed = true;
        }

        var balance = await ResolveExerciseAsync(
            db,
            state,
            row.BalanceExerciseId,
            row.BalanceExercise,
            row.BalanceArrows,
            BalanceCategorySlug,
            cancellationToken);

        if (balance is not null)
        {
            if (row.BalanceExerciseId != balance.Id)
            {
                row.BalanceExerciseId = balance.Id;
                changed = true;
            }
        }
        else if (row.BalanceExerciseId.HasValue && !state.ExercisesById.ContainsKey(row.BalanceExerciseId.Value))
        {
            row.BalanceExerciseId = null;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(row.BalanceExercise))
        {
            row.BalanceExercise = string.Empty;
            changed = true;
        }

        var objective = await ResolveExerciseAsync(
            db,
            state,
            row.ObjectiveExerciseId,
            row.ObjectiveExercise,
            row.ObjectiveArrows,
            ObjectiveCategorySlug,
            cancellationToken);

        if (objective is not null)
        {
            if (row.ObjectiveExerciseId != objective.Id)
            {
                row.ObjectiveExerciseId = objective.Id;
                changed = true;
            }
        }
        else if (row.ObjectiveExerciseId.HasValue && !state.ExercisesById.ContainsKey(row.ObjectiveExerciseId.Value))
        {
            row.ObjectiveExerciseId = null;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(row.ObjectiveExercise))
        {
            row.ObjectiveExercise = string.Empty;
            changed = true;
        }

        return changed;
    }

    private async Task<Exercise?> ResolveExerciseAsync(
        ApplicationDbContext db,
        LinkState state,
        int? currentExerciseId,
        string rawText,
        int minArrows,
        string targetCategorySlug,
        CancellationToken cancellationToken)
    {
        if (currentExerciseId.HasValue && state.ExercisesById.TryGetValue(currentExerciseId.Value, out var currentExercise))
        {
            return currentExercise;
        }

        var normalized = NormalizeText(rawText);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        if (state.CategoriesBySlug.TryGetValue(targetCategorySlug, out var targetCategory))
        {
            var inCategoryKey = BuildCategoryTitleKey(targetCategory.Id, normalized);
            if (state.ExercisesByCategoryAndTitle.TryGetValue(inCategoryKey, out var categoryMatch))
            {
                return categoryMatch;
            }
        }

        if (state.ExercisesByNormalizedTitle.TryGetValue(normalized, out var globalMatch))
        {
            return globalMatch;
        }

        if (targetCategory is null)
        {
            targetCategory = state.CategoriesBySlug.Values.FirstOrDefault();
            if (targetCategory is null)
            {
                return null;
            }
        }

        var nextSortOrder = state.NextSortOrderByCategory.TryGetValue(targetCategory.Id, out var value) ? value : 1;
        var title = TrimToMaxLength(normalized, 500);

        var exercise = new Exercise
        {
            CategoryId = targetCategory.Id,
            Code = BuildAutoCode(targetCategory.Slug, nextSortOrder),
            Title = title,
            MinArrows = Math.Max(0, minArrows),
            ExtendedDescription = title,
            SortOrder = nextSortOrder
        };

        db.Exercises.Add(exercise);
        await db.SaveChangesAsync(cancellationToken);

        state.NextSortOrderByCategory[targetCategory.Id] = nextSortOrder + 1;
        state.ExercisesById[exercise.Id] = exercise;
        state.ExercisesByCategoryAndTitle[BuildCategoryTitleKey(targetCategory.Id, normalized)] = exercise;
        state.ExercisesByNormalizedTitle[normalized] = exercise;

        return exercise;
    }

    private static string BuildAutoCode(string slug, int sortOrder)
    {
        var prefix = slug.Length <= 4 ? slug : slug[..4];
        return $"AUTO-{prefix}-{sortOrder:000}";
    }

    private static string TrimToMaxLength(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static string NormalizeText(string? value)
    {
        var compact = Regex.Replace(value ?? string.Empty, "\\s+", " ").Trim();
        compact = compact.TrimStart('-', '–', '—').Trim().TrimEnd('.');
        return compact;
    }

    private static string BuildCategoryTitleKey(int categoryId, string normalizedTitle)
    {
        return $"{categoryId}|{normalizedTitle.ToUpperInvariant()}";
    }

    private static List<TrainingSessionPlanRow> DeserializeRows(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<TrainingSessionPlanRow>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static bool MaybeNeedsSync(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        return MissingExerciseIdRegex.IsMatch(json)
            || LegacyExerciseTextRegex.IsMatch(json);
    }

    private static bool RowsNeedRelink(IEnumerable<TrainingSessionPlanRow> rows, LinkState state)
    {
        foreach (var row in rows)
        {
            if (NeedsRelink(row.StrengthExerciseId, row.StrengthExercise, state)) return true;
            if (NeedsRelink(row.BalanceExerciseId, row.BalanceExercise, state)) return true;
            if (NeedsRelink(row.ObjectiveExerciseId, row.ObjectiveExercise, state)) return true;
        }

        return false;
    }

    private static bool NeedsRelink(int? exerciseId, string legacyText, LinkState state)
    {
        if (!string.IsNullOrWhiteSpace(legacyText))
        {
            return true;
        }

        if (!exerciseId.HasValue)
        {
            return false;
        }

        return !state.ExercisesById.ContainsKey(exerciseId.Value);
    }

    private static async Task<LinkState> BuildStateAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var categories = await db.ExerciseCategories
            .OrderBy(c => c.SortOrder)
            .ToListAsync(cancellationToken);

        var exercises = await db.Exercises.ToListAsync(cancellationToken);

        var categoriesBySlug = categories.ToDictionary(c => c.Slug, c => c);

        var exercisesById = exercises.ToDictionary(e => e.Id, e => e);

        var exercisesByCategoryAndTitle = new Dictionary<string, Exercise>();
        var exercisesByNormalizedTitle = new Dictionary<string, Exercise>(StringComparer.OrdinalIgnoreCase);

        foreach (var exercise in exercises)
        {
            var normalizedTitle = NormalizeText(exercise.Title);
            if (string.IsNullOrWhiteSpace(normalizedTitle))
            {
                continue;
            }

            exercisesByCategoryAndTitle[BuildCategoryTitleKey(exercise.CategoryId, normalizedTitle)] = exercise;

            if (!exercisesByNormalizedTitle.ContainsKey(normalizedTitle))
            {
                exercisesByNormalizedTitle[normalizedTitle] = exercise;
            }
        }

        var nextSortOrderByCategory = exercises
            .GroupBy(e => e.CategoryId)
            .ToDictionary(group => group.Key, group => group.Max(e => e.SortOrder) + 1);

        foreach (var category in categories)
        {
            if (!nextSortOrderByCategory.ContainsKey(category.Id))
            {
                nextSortOrderByCategory[category.Id] = 1;
            }
        }

        return new LinkState(
            CategoriesBySlug: categoriesBySlug,
            ExercisesById: exercisesById,
            ExercisesByCategoryAndTitle: exercisesByCategoryAndTitle,
            ExercisesByNormalizedTitle: exercisesByNormalizedTitle,
            NextSortOrderByCategory: nextSortOrderByCategory);
    }

    private sealed record LinkState(
        Dictionary<string, ExerciseCategory> CategoriesBySlug,
        Dictionary<int, Exercise> ExercisesById,
        Dictionary<string, Exercise> ExercisesByCategoryAndTitle,
        Dictionary<string, Exercise> ExercisesByNormalizedTitle,
        Dictionary<int, int> NextSortOrderByCategory);
}

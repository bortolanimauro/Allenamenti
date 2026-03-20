using Microsoft.EntityFrameworkCore;
using TestGemini.Data;

namespace TestGemini.Services;

public interface IExercisePickerService
{
    /// <summary>
    /// Picks an exercise matching the given category slug and difficulty range.
    /// Anti-repetition: exercises used in the current session window are penalised
    /// (preferred-last) but not fully excluded, so we never get stuck.
    /// </summary>
    Task<Exercise?> PickAsync(
        string categorySlug,
        decimal scoreMin,
        decimal scoreMax,
        ICollection<int> recentlyUsedIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fallback: picks any exercise in the category regardless of score,
    /// preferring the closest score to the midpoint of the requested range.
    /// </summary>
    Task<Exercise?> PickFallbackAsync(
        string categorySlug,
        decimal scoreMin,
        decimal scoreMax,
        ICollection<int> recentlyUsedIds,
        CancellationToken cancellationToken = default);
}

public sealed class ExercisePickerService(IDbContextFactory<ApplicationDbContext> dbFactory) : IExercisePickerService
{
    public async Task<Exercise?> PickAsync(
        string categorySlug,
        decimal scoreMin,
        decimal scoreMax,
        ICollection<int> recentlyUsedIds,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var (rangeMin, rangeMax) = NormalizeRange(scoreMin, scoreMax);
        var target = (rangeMin + rangeMax) / 2m;

        var candidates = await db.Exercises
            .Include(e => e.Category)
            .Where(e =>
                e.Category.Slug == categorySlug &&
                e.DifficultyScore != null &&
                e.DifficultyScore >= rangeMin &&
                e.DifficultyScore <= rangeMax)
            .ToListAsync(cancellationToken);

        if (candidates.Count == 0)
            return null;

        var ranked = RankByTarget(candidates, recentlyUsedIds, target);
        return PickTopWithVariety(ranked, 4);
    }

    public async Task<Exercise?> PickFallbackAsync(
        string categorySlug,
        decimal scoreMin,
        decimal scoreMax,
        ICollection<int> recentlyUsedIds,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var allInCategory = await db.Exercises
            .Include(e => e.Category)
            .Where(e => e.Category.Slug == categorySlug)
            .ToListAsync(cancellationToken);

        if (allInCategory.Count == 0)
            return null;

        var (rangeMin, rangeMax) = NormalizeRange(scoreMin, scoreMax);
        var target = (rangeMin + rangeMax) / 2m;

        var ranked = RankByTarget(allInCategory, recentlyUsedIds, target);
        return PickTopWithVariety(ranked, 5);
    }

    private static (decimal min, decimal max) NormalizeRange(decimal min, decimal max)
    {
        var clampedMin = Math.Clamp(min, 1.0m, 10.0m);
        var clampedMax = Math.Clamp(max, 1.0m, 10.0m);
        return clampedMin <= clampedMax ? (clampedMin, clampedMax) : (clampedMax, clampedMin);
    }

    private static List<Exercise> RankByTarget(IEnumerable<Exercise> source, ICollection<int> recentlyUsedIds, decimal target)
    {
        var list = source.ToList();
        var randomTieBreak = list.ToDictionary(ex => ex.Id, _ => Random.Shared.NextDouble());

        return list
            .OrderBy(ex => recentlyUsedIds.Contains(ex.Id) ? 1 : 0)
            .ThenBy(ex => ex.DifficultyScore.HasValue ? Math.Abs(ex.DifficultyScore.Value - target) : 999m)
            .ThenBy(ex => ex.MinArrows)
            .ThenBy(ex => randomTieBreak[ex.Id])
            .ToList();
    }

    private static Exercise? PickTopWithVariety(IReadOnlyList<Exercise> ranked, int topWindow)
    {
        if (ranked.Count == 0)
            return null;

        var take = Math.Min(Math.Max(1, topWindow), ranked.Count);
        var index = Random.Shared.Next(take);
        return ranked[index];
    }
}

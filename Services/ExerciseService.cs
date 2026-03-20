using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TestGemini.Data;

namespace TestGemini.Services;

public sealed class ExerciseService(IDbContextFactory<ApplicationDbContext> dbFactory) : IExerciseService
{
    public async Task<List<ExerciseCategory>> GetCategoriesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.ExerciseCategories.OrderBy(c => c.SortOrder).ToListAsync();
    }

    public async Task<Dictionary<int, Exercise>> GetByIdsAsync(IEnumerable<int> exerciseIds)
    {
        var ids = exerciseIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Exercises
            .Where(e => ids.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id);
    }

    public async Task<ExerciseCategory> CreateCategoryAsync(string categoryName)
    {
        var cleanName = (categoryName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanName))
            throw new ArgumentException("Il nome categoria non puo essere vuoto.", nameof(categoryName));

        var slug = BuildSlug(cleanName);

        await using var db = await dbFactory.CreateDbContextAsync();

        var alreadyExists = await db.ExerciseCategories.AnyAsync(c => c.Slug == slug);
        if (alreadyExists)
            throw new InvalidOperationException("Esiste gia una categoria con nome simile.");

        var maxSortOrder = await db.ExerciseCategories.Select(c => (int?)c.SortOrder).MaxAsync() ?? 0;

        var category = new ExerciseCategory
        {
            Name = cleanName,
            Slug = slug,
            SortOrder = maxSortOrder + 1
        };

        db.ExerciseCategories.Add(category);
        await db.SaveChangesAsync();
        return category;
    }

    public async Task<List<Exercise>> GetExercisesAsync(int? categoryId = null, string? search = null, decimal? scoreMin = null, decimal? scoreMax = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var q = db.Exercises.Include(e => e.Category).AsQueryable();
        if (categoryId.HasValue)
            q = q.Where(e => e.CategoryId == categoryId.Value);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(e => e.Title.Contains(search) || e.Code.Contains(search));
        if (scoreMin.HasValue)
            q = q.Where(e => e.DifficultyScore.HasValue && e.DifficultyScore.Value >= scoreMin.Value);
        if (scoreMax.HasValue)
            q = q.Where(e => e.DifficultyScore.HasValue && e.DifficultyScore.Value <= scoreMax.Value);
        return await q.OrderBy(e => e.CategoryId).ThenBy(e => e.SortOrder).ToListAsync();
    }

    public async Task<Exercise?> GetExerciseAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Exercises
            .Include(e => e.Category)
            .Include(e => e.Media)
            .FirstOrDefaultAsync(e => e.Id == id);
    }

    public async Task<Exercise> CreateExerciseAsync(Exercise exercise)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        db.Exercises.Add(exercise);
        await db.SaveChangesAsync();
        return exercise;
    }

    public async Task UpdateExerciseAsync(Exercise exercise)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        db.Exercises.Update(exercise);
        await db.SaveChangesAsync();
    }

    public async Task DeleteExerciseAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var ex = await db.Exercises.FindAsync(id);
        if (ex is null) return;
        db.Exercises.Remove(ex);
        await db.SaveChangesAsync();
    }

    public async Task<ExerciseMedia> AddMediaAsync(int exerciseId, string mediaType, string fileName)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var media = new ExerciseMedia
        {
            ExerciseId = exerciseId,
            MediaType = mediaType,
            FileName = fileName,
            UploadedAt = DateTime.UtcNow
        };
        db.ExerciseMedia.Add(media);
        await db.SaveChangesAsync();
        return media;
    }

    public async Task DeleteMediaAsync(int mediaId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var media = await db.ExerciseMedia.FindAsync(mediaId);
        if (media is null) return;
        db.ExerciseMedia.Remove(media);
        await db.SaveChangesAsync();
    }

    public async Task<List<ExerciseMedia>> GetMediaAsync(int exerciseId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.ExerciseMedia
            .Where(m => m.ExerciseId == exerciseId)
            .OrderBy(m => m.UploadedAt)
            .ToListAsync();
    }

    static string BuildSlug(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }

        var ascii = sb.ToString().Normalize(NormalizationForm.FormC).ToUpperInvariant();
        var slug = Regex.Replace(ascii, "[^A-Z0-9]+", "_").Trim('_');
        return string.IsNullOrWhiteSpace(slug) ? $"CAT_{Guid.NewGuid():N}"[..12] : slug;
    }
}

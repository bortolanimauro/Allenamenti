using Microsoft.EntityFrameworkCore;
using TestGemini.Data;

namespace TestGemini.Services;

public interface ISavedPlanService
{
    Task<int> SaveAsync(string coachId, string title, string planJson);
    Task<List<SavedPlan>> GetByCoachAsync(string coachId);
    Task AssignAsync(int savedPlanId, string coachId, string athleteId, string? publishedTitle = null);
    Task DeleteAsync(int savedPlanId, string coachId);
    Task UpdateAsync(int savedPlanId, string coachId, string planJson);
}

public sealed class SavedPlanService(IDbContextFactory<ApplicationDbContext> dbFactory) : ISavedPlanService
{
    public async Task<int> SaveAsync(string coachId, string title, string planJson)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var savedPlan = new SavedPlan
        {
            CoachId = coachId,
            Title = title,
            PlanJson = planJson,
            CreatedAt = DateTime.UtcNow
        };

        db.SavedPlans.Add(savedPlan);
        await db.SaveChangesAsync();
        return savedPlan.Id;
    }

    public async Task<List<SavedPlan>> GetByCoachAsync(string coachId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.SavedPlans
            .Where(p => p.CoachId == coachId)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();
    }

    public async Task AssignAsync(int savedPlanId, string coachId, string athleteId, string? publishedTitle = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var savedPlan = await db.SavedPlans.FirstOrDefaultAsync(p => p.Id == savedPlanId && p.CoachId == coachId);
        if (savedPlan is null) return;

        db.PublishedPlans.Add(new PublishedPlan
        {
            CoachId = coachId,
            AthleteId = athleteId,
            Title = string.IsNullOrWhiteSpace(publishedTitle) ? savedPlan.Title : publishedTitle.Trim(),
            PlanJson = savedPlan.PlanJson,
            PublishedAt = DateTime.UtcNow,
            IsActive = true
        });

        await db.SaveChangesAsync();
    }

    public async Task DeleteAsync(int savedPlanId, string coachId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var savedPlan = await db.SavedPlans.FirstOrDefaultAsync(p => p.Id == savedPlanId && p.CoachId == coachId);
        if (savedPlan is null) return;

        db.SavedPlans.Remove(savedPlan);
        await db.SaveChangesAsync();
    }

    public async Task UpdateAsync(int savedPlanId, string coachId, string planJson)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var savedPlan = await db.SavedPlans.FirstOrDefaultAsync(p => p.Id == savedPlanId && p.CoachId == coachId);
        if (savedPlan is null) return;

        savedPlan.PlanJson = planJson;
        db.SavedPlans.Update(savedPlan);
        await db.SaveChangesAsync();
    }
}
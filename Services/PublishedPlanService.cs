using Microsoft.EntityFrameworkCore;
using TestGemini.Data;

namespace TestGemini.Services;

public interface IPublishedPlanService
{
    Task PublishAsync(string coachId, string athleteId, string title, string planJson);
    Task<List<PublishedPlan>> GetForAthleteAsync(string athleteId);
    Task<List<PublishedPlan>> GetByCoachAsync(string coachId);
    Task DeactivateAsync(int planId, string coachId);
    Task UpdateAsync(int planId, string coachId, string planJson);
}

public sealed class PublishedPlanService(IDbContextFactory<ApplicationDbContext> dbFactory) : IPublishedPlanService
{
    public async Task PublishAsync(string coachId, string athleteId, string title, string planJson)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        db.PublishedPlans.Add(new PublishedPlan
        {
            CoachId = coachId,
            AthleteId = athleteId,
            Title = title,
            PlanJson = planJson,
            PublishedAt = DateTime.UtcNow,
            IsActive = true
        });
        await db.SaveChangesAsync();
    }

    public async Task<List<PublishedPlan>> GetForAthleteAsync(string athleteId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.PublishedPlans
            .Where(p => p.AthleteId == athleteId)
            .Include(p => p.Coach)
            .OrderByDescending(p => p.PublishedAt)
            .ToListAsync();
    }

    public async Task<List<PublishedPlan>> GetByCoachAsync(string coachId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.PublishedPlans
            .Where(p => p.CoachId == coachId)
            .Include(p => p.Athlete)
            .OrderByDescending(p => p.PublishedAt)
            .ToListAsync();
    }

    public async Task DeactivateAsync(int planId, string coachId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var plan = await db.PublishedPlans.FirstOrDefaultAsync(p => p.Id == planId && p.CoachId == coachId);
        if (plan is null) return;
        plan.IsActive = false;
        await db.SaveChangesAsync();
    }

    public async Task UpdateAsync(int planId, string coachId, string planJson)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var plan = await db.PublishedPlans.FirstOrDefaultAsync(p => p.Id == planId && p.CoachId == coachId);
        if (plan is null) return;

        plan.PlanJson = planJson;
        db.PublishedPlans.Update(plan);
        await db.SaveChangesAsync();
    }
}

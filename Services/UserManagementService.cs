using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TestGemini.Data;

namespace TestGemini.Services;

public interface IUserManagementService
{
    Task<List<ApplicationUser>> GetAllUsersAsync();
    Task<List<(ApplicationUser User, IList<string> Roles)>> GetAllUsersWithRolesAsync();
    Task<List<ApplicationUser>> GetUsersByRoleAsync(string role);
    Task EnableUserAsync(string userId, bool enabled);
    Task SetRoleMembershipAsync(string userId, string role, bool isMember);
    Task<(bool Success, string Message)> CreateUserAsync(string displayName, string email, string password, bool enabled, IReadOnlyCollection<string> roles);
    Task<(bool Success, string Message)> DeleteUserAsync(string userId, string? actingUserId = null);
    Task<List<ApplicationUser>> GetAthletesForCoachAsync(string coachId);
    Task<List<ApplicationUser>> GetUnassignedAthletesAsync();
    Task AddAthleteToCoachAsync(string coachId, string athleteId);
    Task RemoveAthleteFromCoachAsync(string coachId, string athleteId);
    Task<string?> GetCoachForAthleteAsync(string athleteId);
}

public sealed class UserManagementService(
    UserManager<ApplicationUser> userManager,
    IDbContextFactory<ApplicationDbContext> dbFactory) : IUserManagementService
{
    public async Task<List<ApplicationUser>> GetAllUsersAsync() =>
        await userManager.Users.OrderBy(u => u.DisplayName).ToListAsync();

    public async Task<List<(ApplicationUser User, IList<string> Roles)>> GetAllUsersWithRolesAsync()
    {
        var users = await userManager.Users.OrderBy(u => u.DisplayName).ToListAsync();
        var result = new List<(ApplicationUser, IList<string>)>();
        foreach (var user in users)
        {
            var roles = await userManager.GetRolesAsync(user);
            result.Add((user, roles));
        }
        return result;
    }

    public async Task<List<ApplicationUser>> GetUsersByRoleAsync(string role)
    {
        var users = await userManager.GetUsersInRoleAsync(role);
        return [.. users.OrderBy(u => u.DisplayName)];
    }

    public async Task EnableUserAsync(string userId, bool enabled)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null) return;
        user.IsEnabled = enabled;
        await userManager.UpdateAsync(user);
    }

    public async Task SetRoleMembershipAsync(string userId, string role, bool isMember)
    {
        if (!AppRoles.All.Contains(role)) return;

        var user = await userManager.FindByIdAsync(userId);
        if (user is null) return;

        var currentlyInRole = await userManager.IsInRoleAsync(user, role);
        if (isMember && !currentlyInRole)
        {
            await userManager.AddToRoleAsync(user, role);
        }
        else if (!isMember && currentlyInRole)
        {
            await userManager.RemoveFromRoleAsync(user, role);
        }
    }

    public async Task<(bool Success, string Message)> CreateUserAsync(string displayName, string email, string password, bool enabled, IReadOnlyCollection<string> roles)
    {
        var trimmedName = displayName.Trim();
        var trimmedEmail = email.Trim();

        if (string.IsNullOrWhiteSpace(trimmedName))
            return (false, "Inserisci un nome utente.");

        if (string.IsNullOrWhiteSpace(trimmedEmail))
            return (false, "Inserisci un'email valida.");

        if (string.IsNullOrWhiteSpace(password))
            return (false, "Inserisci una password.");

        if (await userManager.FindByEmailAsync(trimmedEmail) is not null)
            return (false, "Esiste gi\u00e0 un utente con questa email.");

        if (roles.Any(r => !AppRoles.All.Contains(r)))
            return (false, "Sono stati selezionati ruoli non validi.");

        var user = new ApplicationUser
        {
            UserName = trimmedEmail,
            Email = trimmedEmail,
            DisplayName = trimmedName,
            IsEnabled = enabled,
            EmailConfirmed = true
        };

        var createResult = await userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
            return (false, string.Join(" ", createResult.Errors.Select(e => e.Description)));

        var selectedRoles = roles.Distinct().ToArray();
        if (selectedRoles.Length > 0)
        {
            var roleResult = await userManager.AddToRolesAsync(user, selectedRoles);
            if (!roleResult.Succeeded)
            {
                await userManager.DeleteAsync(user);
                return (false, string.Join(" ", roleResult.Errors.Select(e => e.Description)));
            }
        }

        return (true, $"Utente '{trimmedName}' creato con successo.");
    }

    public async Task<(bool Success, string Message)> DeleteUserAsync(string userId, string? actingUserId = null)
    {
        if (!string.IsNullOrWhiteSpace(actingUserId) && string.Equals(userId, actingUserId, StringComparison.Ordinal))
            return (false, "Non puoi eliminare il tuo stesso account.");

        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return (false, "Utente non trovato.");

        if (await userManager.IsInRoleAsync(user, AppRoles.Admin))
        {
            var admins = await userManager.GetUsersInRoleAsync(AppRoles.Admin);
            if (admins.Count <= 1)
                return (false, "Non puoi eliminare l'ultimo amministratore del sistema.");
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        db.CoachAthleteLinks.RemoveRange(db.CoachAthleteLinks.Where(l => l.CoachId == userId || l.AthleteId == userId));
        db.PublishedPlans.RemoveRange(db.PublishedPlans.Where(p => p.CoachId == userId || p.AthleteId == userId));
        db.CoachSettings.RemoveRange(db.CoachSettings.Where(c => c.CoachId == userId));
        await db.SaveChangesAsync();

        var deleteResult = await userManager.DeleteAsync(user);
        if (!deleteResult.Succeeded)
            return (false, string.Join(" ", deleteResult.Errors.Select(e => e.Description)));

        return (true, $"Utente '{user.DisplayName}' eliminato.");
    }

    public async Task<List<ApplicationUser>> GetAthletesForCoachAsync(string coachId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CoachAthleteLinks
            .Where(l => l.CoachId == coachId)
            .Include(l => l.Athlete)
            .Select(l => l.Athlete)
            .OrderBy(a => a.DisplayName)
            .ToListAsync();
    }

    public async Task<List<ApplicationUser>> GetUnassignedAthletesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var assignedIds = await db.CoachAthleteLinks.Select(l => l.AthleteId).ToListAsync();
        var athletes = await userManager.GetUsersInRoleAsync(AppRoles.Athlete);
        return athletes.Where(a => !assignedIds.Contains(a.Id)).OrderBy(a => a.DisplayName).ToList();
    }

    public async Task AddAthleteToCoachAsync(string coachId, string athleteId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var exists = await db.CoachAthleteLinks.AnyAsync(l => l.CoachId == coachId && l.AthleteId == athleteId);
        if (exists) return;
        db.CoachAthleteLinks.Add(new CoachAthleteLink { CoachId = coachId, AthleteId = athleteId });
        await db.SaveChangesAsync();
    }

    public async Task RemoveAthleteFromCoachAsync(string coachId, string athleteId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var link = await db.CoachAthleteLinks.FirstOrDefaultAsync(l => l.CoachId == coachId && l.AthleteId == athleteId);
        if (link is null) return;
        db.CoachAthleteLinks.Remove(link);
        await db.SaveChangesAsync();
    }

    public async Task<string?> GetCoachForAthleteAsync(string athleteId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var link = await db.CoachAthleteLinks.FirstOrDefaultAsync(l => l.AthleteId == athleteId);
        return link?.CoachId;
    }
}

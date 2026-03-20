using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TestGemini.Data;

namespace TestGemini.Services;

public interface ICoachSettingsService
{
    Task<string?> GetApiKeyAsync(string coachId);
    Task SaveApiKeyAsync(string coachId, string apiKey);
}

public sealed class CoachSettingsService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    IDataProtectionProvider dataProtectionProvider,
    ILogger<CoachSettingsService> logger) : ICoachSettingsService
{
    private const string ProtectedPrefix = "enc:v1:";
    private readonly IDataProtector protector = dataProtectionProvider.CreateProtector("TestGemini.CoachSettings.GeminiApiKey.v1");

    public async Task<string?> GetApiKeyAsync(string coachId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var settings = await db.CoachSettings.FindAsync(coachId);
        if (settings is null || string.IsNullOrWhiteSpace(settings.GeminiApiKey))
        {
            return null;
        }

        var raw = settings.GeminiApiKey.Trim();
        if (!raw.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
        {
            // Legacy plaintext value kept for backward compatibility.
            return raw;
        }

        try
        {
            var payload = raw[ProtectedPrefix.Length..];
            return protector.Unprotect(payload);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Unable to decrypt coach API key for coach {CoachId}.", coachId);
            return null;
        }
    }

    public async Task SaveApiKeyAsync(string coachId, string apiKey)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var normalized = (apiKey ?? string.Empty).Trim();
        var valueToStore = string.IsNullOrWhiteSpace(normalized)
            ? string.Empty
            : ProtectedPrefix + protector.Protect(normalized);

        var settings = await db.CoachSettings.FindAsync(coachId);
        if (settings is null)
        {
            db.CoachSettings.Add(new CoachSettings { CoachId = coachId, GeminiApiKey = valueToStore });
        }
        else
        {
            settings.GeminiApiKey = valueToStore;
            settings.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
    }
}

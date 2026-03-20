using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TestGemini.Models;

namespace TestGemini.Data;

public sealed class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>();
        var connectionString = ResolveConnectionString();

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Unable to resolve PostgreSQL connection string for EF design-time operations. " +
                "Set TESTGEMINI_CONNECTIONSTRING or ConnectionStrings__DefaultConnection, " +
                "or configure App_Data/db-config.json via /setup.");
        }

        optionsBuilder.UseNpgsql(connectionString);
        return new ApplicationDbContext(optionsBuilder.Options);
    }

    private static string? ResolveConnectionString()
    {
        var envConn = Environment.GetEnvironmentVariable("TESTGEMINI_CONNECTIONSTRING");
        if (!string.IsNullOrWhiteSpace(envConn))
        {
            return envConn;
        }

        var defaultConn = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        if (!string.IsNullOrWhiteSpace(defaultConn))
        {
            return defaultConn;
        }

        var configPath = FindDbConfigPath();
        if (!File.Exists(configPath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(configPath);
            var config = JsonSerializer.Deserialize<DatabaseConfig>(json);
            return config?.IsComplete == true ? config.ToConnectionString() : null;
        }
        catch
        {
            return null;
        }
    }

    private static string FindDbConfigPath()
    {
        var current = new DirectoryInfo(Directory.GetCurrentDirectory());

        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "App_Data", "db-config.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return Path.Combine(Directory.GetCurrentDirectory(), "App_Data", "db-config.json");
    }
}

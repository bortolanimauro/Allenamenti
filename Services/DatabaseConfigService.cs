using System.Text.Json;
using TestGemini.Models;

namespace TestGemini.Services;

public interface IDatabaseConfigService
{
    bool IsConfigured { get; }
    DatabaseConfig? GetConfig();
    string? GetConnectionString();
    Task SaveConfigAsync(DatabaseConfig config);
    void Invalidate();
}

public sealed class DatabaseConfigService : IDatabaseConfigService
{
    private readonly string _configPath;
    private DatabaseConfig? _cached;
    private bool _loaded;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public DatabaseConfigService(string? contentRootPath = null)
    {
        var rootPath = string.IsNullOrWhiteSpace(contentRootPath)
            ? Directory.GetCurrentDirectory()
            : contentRootPath;
        _configPath = Path.Combine(rootPath, "App_Data", "db-config.json");
    }

    private DatabaseConfig? Load()
    {
        if (!File.Exists(_configPath)) return null;
        try
        {
            var json = File.ReadAllText(_configPath);
            return JsonSerializer.Deserialize<DatabaseConfig>(json);
        }
        catch { return null; }
    }

    private DatabaseConfig? EnsureLoaded()
    {
        if (!_loaded)
        {
            _cached = Load();
            _loaded = true;
        }
        return _cached;
    }

    public bool IsConfigured => EnsureLoaded()?.IsComplete == true;

    public DatabaseConfig? GetConfig() => EnsureLoaded();

    public string? GetConnectionString()
    {
        var cfg = EnsureLoaded();
        return cfg?.IsComplete == true ? cfg.ToConnectionString() : null;
    }

    public async Task SaveConfigAsync(DatabaseConfig config)
    {
        await _lock.WaitAsync();
        try
        {
            var directory = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(_configPath, json);
            _cached = config;
            _loaded = true;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Invalidate()
    {
        _cached = null;
        _loaded = false;
    }
}

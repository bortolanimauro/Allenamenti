namespace TestGemini.Models;

public sealed class DatabaseConfig
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5432;
    public string DatabaseName { get; set; } = "Allenamenti";
    public string Username { get; set; } = "postgres";
    public string Password { get; set; } = "";

    public string ToConnectionString() =>
        $"Host={Host};Port={Port};Database={DatabaseName};Username={Username};Password={Password};Include Error Detail=true;";

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Host)
        && !string.IsNullOrWhiteSpace(DatabaseName)
        && !string.IsNullOrWhiteSpace(Username)
        && !string.IsNullOrWhiteSpace(Password);
}

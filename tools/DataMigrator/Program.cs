using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Npgsql;

var sourceConn = Environment.GetEnvironmentVariable("MSSQL_CONNECTIONSTRING")
    ?? "Server=localhost,1433;Database=TestGemini;User Id=sa;Password=TestGemini@2024!;TrustServerCertificate=True;";

var targetConn = Environment.GetEnvironmentVariable("POSTGRES_CONNECTIONSTRING")
    ?? ReadPostgresConnectionFromConfig()
    ?? "Host=localhost;Port=5432;Database=Allenamenti;Username=postgres;Password=TestGemini@2024!;Include Error Detail=true;";

var tableOrder = new[]
{
    "AspNetRoles",
    "AspNetUsers",
    "ExerciseCategories",
    "AspNetRoleClaims",
    "AspNetUserClaims",
    "AspNetUserLogins",
    "AspNetUserRoles",
    "AspNetUserTokens",
    "CoachAthleteLinks",
    "CoachSettings",
    "SavedPlans",
    "PublishedPlans",
    "Exercises",
    "ExerciseMedia"
};

await using var source = new SqlConnection(sourceConn);
await using var target = new NpgsqlConnection(targetConn);
await source.OpenAsync();
await target.OpenAsync();

await using var tx = await target.BeginTransactionAsync();

await TruncateTargetAsync(target, tx, tableOrder);

var report = new List<string>();

foreach (var table in tableOrder)
{
    var copied = await CopyTableAsync(source, target, tx, table);
    await ResetIdentityAsync(target, tx, table);
    report.Add($"{table}: {copied}");
}

await tx.CommitAsync();

Console.WriteLine("Migration completed successfully.");
foreach (var line in report)
{
    Console.WriteLine(line);
}

return;

static string? ReadPostgresConnectionFromConfig()
{
    try
    {
        var root = Directory.GetCurrentDirectory();
        var configPath = Path.Combine(root, "App_Data", "db-config.json");
        if (!File.Exists(configPath))
        {
            return null;
        }

        var json = File.ReadAllText(configPath);
        var cfg = JsonSerializer.Deserialize<DbConfig>(json);
        if (cfg is null || string.IsNullOrWhiteSpace(cfg.Host) || string.IsNullOrWhiteSpace(cfg.DatabaseName) || string.IsNullOrWhiteSpace(cfg.Username))
        {
            return null;
        }

        return $"Host={cfg.Host};Port={cfg.Port};Database={cfg.DatabaseName};Username={cfg.Username};Password={cfg.Password};Include Error Detail=true;";
    }
    catch
    {
        return null;
    }
}

static async Task TruncateTargetAsync(NpgsqlConnection target, NpgsqlTransaction tx, IEnumerable<string> tables)
{
    var tableList = string.Join(", ", tables.Select(t => $"\"{t}\""));
    var sql = $"TRUNCATE TABLE {tableList} RESTART IDENTITY CASCADE;";

    await using var cmd = new NpgsqlCommand(sql, target, tx);
    await cmd.ExecuteNonQueryAsync();
}

static async Task<int> CopyTableAsync(SqlConnection source, NpgsqlConnection target, NpgsqlTransaction tx, string table)
{
    var rows = 0;

    var selectSql = $"SELECT * FROM [{table}]";
    await using var sourceCmd = new SqlCommand(selectSql, source);
    await using var reader = await sourceCmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess);

    var schema = reader.GetColumnSchema();
    var columns = schema.Select(c => c.ColumnName!).ToArray();

    if (columns.Length == 0)
    {
        return 0;
    }

    var quotedColumns = string.Join(", ", columns.Select(c => $"\"{c}\""));
    var paramNames = string.Join(", ", columns.Select((_, i) => $"@p{i}"));
    var insertSql = $"INSERT INTO \"{table}\" ({quotedColumns}) VALUES ({paramNames});";

    while (await reader.ReadAsync())
    {
        await using var insert = new NpgsqlCommand(insertSql, target, tx);

        for (var i = 0; i < columns.Length; i++)
        {
            var value = await reader.IsDBNullAsync(i) ? DBNull.Value : reader.GetValue(i);
            insert.Parameters.AddWithValue($"@p{i}", value ?? DBNull.Value);
        }

        await insert.ExecuteNonQueryAsync();
        rows++;
    }

    return rows;
}

static async Task ResetIdentityAsync(NpgsqlConnection target, NpgsqlTransaction tx, string table)
{
    const string identitySql = """
        SELECT column_name
        FROM information_schema.columns
        WHERE table_schema = 'public'
          AND table_name = @table
          AND is_identity = 'YES';
        """;

    await using var identityCmd = new NpgsqlCommand(identitySql, target, tx);
    identityCmd.Parameters.AddWithValue("@table", table);

    var identityColumns = new List<string>();
    await using (var identityReader = await identityCmd.ExecuteReaderAsync())
    {
        while (await identityReader.ReadAsync())
        {
            identityColumns.Add(identityReader.GetString(0));
        }
    }

    foreach (var column in identityColumns)
    {
        await using var seqCmd = new NpgsqlCommand("SELECT pg_get_serial_sequence(@tbl, @col);", target, tx);
        seqCmd.Parameters.AddWithValue("@tbl", $"\"{table}\"");
        seqCmd.Parameters.AddWithValue("@col", column);

        var seqObj = await seqCmd.ExecuteScalarAsync();
        var sequenceName = seqObj as string;
        if (string.IsNullOrWhiteSpace(sequenceName))
        {
            continue;
        }

        await using var maxCmd = new NpgsqlCommand($"SELECT COALESCE(MAX(\"{column}\"), 0) FROM \"{table}\";", target, tx);
        var maxObj = await maxCmd.ExecuteScalarAsync();
        var maxValue = maxObj is long l ? l : Convert.ToInt64(maxObj ?? 0);

        await using var setvalCmd = new NpgsqlCommand("SELECT setval(@seq, @val, @isCalled);", target, tx);
        setvalCmd.Parameters.AddWithValue("@seq", sequenceName);

        if (maxValue <= 0)
        {
            setvalCmd.Parameters.AddWithValue("@val", 1L);
            setvalCmd.Parameters.AddWithValue("@isCalled", false);
        }
        else
        {
            setvalCmd.Parameters.AddWithValue("@val", maxValue);
            setvalCmd.Parameters.AddWithValue("@isCalled", true);
        }

        await setvalCmd.ExecuteNonQueryAsync();
    }
}

file sealed class DbConfig
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 5432;
    public string DatabaseName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

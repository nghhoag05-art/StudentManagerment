using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StudentManagement.Infrastructure;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.IntegrationTests;

internal sealed class TestDatabase : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("campus-tests-").FullName;

    private string DatabasePath => Path.Combine(_directory, "test.db");

    public WebApplication CreateApp(string? environment = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = _directory,
            EnvironmentName = environment ?? Environments.Production
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = ConnectionString(foreignKeys: null),
            ["Jwt:Key"] = "integration-test-jwt-signing-key-at-least-32-bytes",
        });
        builder.Logging.ClearProviders();
        builder.Services.AddStudentManagement(builder.Configuration, _directory);
        return builder.Build();
    }

    public async Task UpgradeAsync(string? environment = null)
    {
        await using var app = CreateApp(environment);
        await app.InitializeDatabaseAsync();
    }

    public async Task LoadLegacyFixtureAsync(bool includeSections = true)
    {
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "LegacySchema.sql"));
        var selectedSql = includeSections ? sql : sql[..sql.IndexOf("-- BEGIN SECTIONS-V1", StringComparison.Ordinal)];
        await ExecuteAsync(selectedSql);
    }

    public void CopyFrom(string sourcePath)
    {
        // The input is an offline snapshot. Copy any WAL data before SQLite
        // opens the temporary copy and creates its own shared-memory file.
        File.Copy(sourcePath, DatabasePath);
        if (File.Exists(sourcePath + "-wal"))
        {
            File.Copy(sourcePath + "-wal", DatabasePath + "-wal");
        }
    }

    public async Task<SqliteConnection> OpenConnectionAsync(int timeoutSeconds = 5)
    {
        var connection = new SqliteConnection(ConnectionString(timeoutSeconds));
        try
        {
            await connection.OpenAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("The query returned no value."));
    }

    public async Task<string[]> RowsAsync(string sql)
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            var values = new object[reader.FieldCount];
            reader.GetValues(values);
            rows.Add(System.Text.Json.JsonSerializer.Serialize(values));
        }

        return [.. rows];
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string ConnectionString(int timeoutSeconds = 5, bool? foreignKeys = true) => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        ForeignKeys = foreignKeys,
        DefaultTimeout = timeoutSeconds,
        Pooling = false
    }.ToString();
}

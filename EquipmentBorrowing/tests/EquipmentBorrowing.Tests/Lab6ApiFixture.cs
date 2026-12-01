using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace EquipmentBorrowing.Tests;

public sealed class Lab6PostgresFactAttribute : FactAttribute
{
    public Lab6PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LAB6_TEST_CONNECTION_STRING")))
            Skip = "Set LAB6_TEST_CONNECTION_STRING to the dedicated campus_equipment_lab6_test PostgreSQL database to run Lab 6 integration tests.";
    }
}

public sealed class Lab6ApiFixture : IDisposable
{
    public static readonly DateOnly TestDate = new(2026, 11, 10);

    private readonly WebApplicationFactory<Program>? _factory;
    private readonly NpgsqlConnectionStringBuilder? _connection;

    public bool IsConfigured => _factory is not null;
    public HttpClient? Client { get; }
    public string ConnectionString => _connection?.ConnectionString
        ?? throw new InvalidOperationException("Lab 6 PostgreSQL is not configured.");

    public Lab6ApiFixture()
    {
        var connectionString = Environment.GetEnvironmentVariable("LAB6_TEST_CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        _connection = new NpgsqlConnectionStringBuilder(connectionString);
        if (!string.Equals(_connection.Database, "campus_equipment_lab6_test", StringComparison.Ordinal))
            throw new InvalidOperationException("Lab 6 tests only run against the dedicated database named campus_equipment_lab6_test. No database was modified.");
        if (!IsLoopbackHost(_connection.Host ?? string.Empty))
            throw new InvalidOperationException("Lab 6 tests require a local PostgreSQL host (localhost or loopback). No database was modified.");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:CampusDb"] = _connection.ConnectionString
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTimeProvider(TestDate));
            });
        });
        var originalConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__CampusDb");
        try
        {
            // Minimal hosting executes Program before WebApplicationFactory's configuration callback.
            // Supply the isolated test connection before CreateClient starts that entry point.
            Environment.SetEnvironmentVariable("ConnectionStrings__CampusDb", _connection.ConnectionString);
            Client = _factory.CreateClient();
        }
        finally
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__CampusDb", originalConnectionString);
        }
    }

    public async Task ResetSeededAsync()
    {
        await ResetAsync(seed: true);
    }

    public async Task ResetEmptyAsync()
    {
        await ResetAsync(seed: false);
    }

    private async Task ResetAsync(bool seed)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using (var cleanup = new NpgsqlCommand("DROP TRIGGER IF EXISTS lab6_fail_after_insert ON \"Borrowings\"; DROP FUNCTION IF EXISTS lab6_fail_after_insert();", connection))
            await cleanup.ExecuteNonQueryAsync();
        await using (var truncate = new NpgsqlCommand("TRUNCATE TABLE \"Borrowings\", \"Equipment\", \"Students\" RESTART IDENTITY CASCADE;", connection))
            await truncate.ExecuteNonQueryAsync();

        if (!seed)
            return;

        var d = TestDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var sql = $"""
            INSERT INTO "Students" ("Id", "StudentNumber", "StudentNumberNormalized", "FullName", "Contact", "IsEligible") VALUES
                ('ST-100', 'ST-100', 'ST-100', 'Ada Cruz', NULL, TRUE),
                ('ST-200', 'ST-200', 'ST-200', 'Ben Diaz', NULL, FALSE),
                ('ST-300', 'ST-300', 'ST-300', 'Cara Lim', NULL, TRUE),
                ('ST-400', 'ST-400', 'ST-400', 'Dani Ong', NULL, TRUE);

            INSERT INTO "Equipment" ("Id", "Identifier", "IdentifierNormalized", "Name", "Description", "IsAvailable") VALUES
                ('EQ-001', 'EQ-001', 'EQ-001', 'Camera', NULL, FALSE),
                ('EQ-002', 'EQ-002', 'EQ-002', 'Laptop', NULL, TRUE),
                ('EQ-003', 'EQ-003', 'EQ-003', 'Projector', NULL, TRUE),
                ('EQ-004', 'EQ-004', 'EQ-004', 'Tablet', NULL, FALSE),
                ('EQ-005', 'EQ-005', 'EQ-005', 'Microphone', NULL, FALSE),
                ('EQ-006', 'EQ-006', 'EQ-006', 'Tripod', NULL, TRUE),
                ('EQ-007', 'EQ-007', 'EQ-007', 'Speaker', NULL, TRUE);

            INSERT INTO "Borrowings" ("Id", "StudentId", "EquipmentId", "CheckoutDate", "ExpectedReturnDate", "ActualReturnDate", "Status") VALUES
                ('BR-100-A', 'ST-100', 'EQ-001', DATE '{TestDate.AddDays(-9):yyyy-MM-dd}', DATE '{TestDate.AddDays(-1):yyyy-MM-dd}', NULL, 'Active'),
                ('BR-100-R', 'ST-100', 'EQ-003', DATE '{TestDate.AddDays(-8):yyyy-MM-dd}', DATE '{TestDate.AddDays(2):yyyy-MM-dd}', DATE '{TestDate.AddDays(-2):yyyy-MM-dd}', 'Returned'),
                ('BR-300-A', 'ST-300', 'EQ-004', DATE '{TestDate.AddDays(-7):yyyy-MM-dd}', DATE '{TestDate.AddDays(2):yyyy-MM-dd}', NULL, 'Active'),
                ('BR-300-B', 'ST-300', 'EQ-005', DATE '{TestDate.AddDays(-7):yyyy-MM-dd}', DATE '{TestDate.AddDays(2):yyyy-MM-dd}', NULL, 'Active');
            """;
        await using var seedCommand = new NpgsqlCommand(sql, connection);
        await seedCommand.ExecuteNonQueryAsync();
    }

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        var result = await command.ExecuteScalarAsync();
        return (T)Convert.ChangeType(result!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<IReadOnlyList<string>> StringListAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
            values.Add(reader.GetString(0));
        return values;
    }

    private static bool IsLoopbackHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        System.Net.IPAddress.TryParse(host, out var address) && System.Net.IPAddress.IsLoopback(address);

    public void Dispose()
    {
        Client?.Dispose();
        _factory?.Dispose();
    }
}

internal sealed class FixedTimeProvider(DateOnly date) : TimeProvider
{
    private readonly DateTimeOffset _now = new(date.Year, date.Month, date.Day, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(date.Year, date.Month, date.Day, 12, 0, 0)));

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    public override DateTimeOffset GetUtcNow() => _now.ToUniversalTime();
}

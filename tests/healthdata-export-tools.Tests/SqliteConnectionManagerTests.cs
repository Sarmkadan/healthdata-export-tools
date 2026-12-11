#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FluentAssertions;
using HealthDataExportTools.Data;
using HealthDataExportTools.Exceptions;
using Microsoft.Data.Sqlite;
using Xunit;

/// <summary>
/// Tests for SqliteConnectionManager class.
/// </summary>
public sealed class SqliteConnectionManagerTests : IDisposable
{
    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), "SqliteConnectionManagerTests_" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Creates the per-test temporary directory used by file-backed tests.
    /// </summary>
    public SqliteConnectionManagerTests()
    {
        Directory.CreateDirectory(_tempDirectory);
    }

    /// <summary>
    /// Removes the per-test temporary directory and releases pooled SQLite connections that hold its files.
    /// </summary>
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    /// <summary>
    /// Tests that GetConnection method returns an open connection.
    /// </summary>
    [Fact]
    public async Task GetConnection_ShouldReturnOpenConnection()
    {
        // Arrange
        var connectionManager = new SqliteConnectionManager(":memory:");

        // Act
        using var connection = connectionManager.GetConnection();
        await connection.OpenAsync().ConfigureAwait(false);

        // Assert
        connection.State.Should().Be(System.Data.ConnectionState.Open);
        await connection.CloseAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that InitializeDatabaseAsync method creates tables in the database.
    /// </summary>
    [Fact]
    public async Task InitializeDatabaseAsync_ShouldCreateTables()
    {
        // Arrange
        var connectionManager = new SqliteConnectionManager(":memory:");

        // Act
        await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false);

        // Assert
        using var connection = connectionManager.GetConnection();
        await connection.OpenAsync().ConfigureAwait(false);

        var tableNames = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type='table';";
            using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync())
            {
                tableNames.Add(reader.GetString(0));
            }
        }

        tableNames.Should().Contain("SleepData");
        tableNames.Should().Contain("HeartRateData");
        tableNames.Should().Contain("SpO2Data");
        tableNames.Should().Contain("StepsData");
        tableNames.Should().Contain("ActivityData");
        tableNames.Should().Contain("HealthMetric");

        await connection.CloseAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that VerifyConnectionAsync method returns true for an open connection.
    /// </summary>
    [Fact]
    public async Task VerifyConnectionAsync_ShouldReturnTrueForOpenConnection()
    {
        // Arrange
        var connectionManager = new SqliteConnectionManager(":memory:");
        await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false); // Ensure DB is initialized

        // Act
        var isConnected = await connectionManager.VerifyConnectionAsync().ConfigureAwait(false);

        // Assert
        isConnected.Should().BeTrue();
    }

    /// <summary>
    /// Tests that VerifyConnectionAsync method returns false for an invalid connection.
    /// </summary>
    [Fact]
    public async Task VerifyConnectionAsync_ShouldReturnFalseForInvalidConnection()
    {
        // Arrange - use a path that won't create a valid database (e.g., a non-existent directory)
        var connectionManager = new SqliteConnectionManager("file:///non-existent-dir/test.db");

        // Act
        var isConnected = await connectionManager.VerifyConnectionAsync().ConfigureAwait(false);

        // Assert
        isConnected.Should().BeFalse();
    }

    /// <summary>
    /// Tests that DatabaseExists method returns false for a non-existent database file.
    /// </summary>
    [Fact]
    public void DatabaseExists_ShouldReturnFalseForNonExistentFile()
    {
        // Arrange
        var tempDbPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".db");
        var connectionManager = new SqliteConnectionManager(tempDbPath);

        // Act
        var exists = connectionManager.DatabaseExists();

        // Assert
        exists.Should().BeFalse();
    }

    /// <summary>
    /// Tests that DatabaseExists method returns true for a created database file.
    /// </summary>
    [Fact]
    public async Task DatabaseExists_ShouldReturnTrueForCreatedFile()
    {
        // Arrange
        var tempDbPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".db");
        var connectionManager = new SqliteConnectionManager(tempDbPath);
        await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false);

        // Act
        var exists = connectionManager.DatabaseExists();

        // Assert
        exists.Should().BeTrue();

        // Cleanup
        connectionManager.DeleteDatabase();
    }

    /// <summary>
    /// Tests that DeleteDatabase method removes the database file.
    /// </summary>
    [Fact]
    public async Task DeleteDatabase_ShouldRemoveDatabaseFile()
    {
        // Arrange
        var tempDbPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".db");
        var connectionManager = new SqliteConnectionManager(tempDbPath);
        await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false); // Create the file

        // Pre-Assert
        File.Exists(tempDbPath).Should().BeTrue();

        // Act
        connectionManager.DeleteDatabase();

        // Assert
        File.Exists(tempDbPath).Should().BeFalse();
    }

    /// <summary>
    /// Tests that GetDatabaseSize method returns the correct size of the database.
    /// </summary>
    [Fact]
    public async Task GetDatabaseSize_ShouldReturnCorrectSize()
    {
        // Arrange
        var tempDbPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".db");
        var connectionManager = new SqliteConnectionManager(tempDbPath);
        await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false); // Create tables, adding some size

        // Act
        var size = connectionManager.GetDatabaseSize();

        // Assert
        size.Should().BeGreaterThan(0); // A newly created DB with schema should have some size

        // Cleanup
        connectionManager.DeleteDatabase();
    }

    /// <summary>
    /// Tests that GetDatabaseSize method returns zero for a non-existent database.
    /// </summary>
    [Fact]
    public void GetDatabaseSize_ShouldReturnZeroForNonExistentDatabase()
    {
        // Arrange
        var connectionManager = new SqliteConnectionManager("nonexistent.db");

        // Act
        var size = connectionManager.GetDatabaseSize();

        // Assert
        size.Should().Be(0);
    }

    /// <summary>
    /// Tests that two managers created for ':memory:' use separate in-memory databases.
    /// </summary>
    [Fact]
    public async Task InMemoryManagers_ShouldNotShareData()
    {
        // Arrange
        using var first = new SqliteConnectionManager(":memory:");
        using var second = new SqliteConnectionManager(":memory:");
        await first.InitializeDatabaseAsync().ConfigureAwait(false);
        await second.InitializeDatabaseAsync().ConfigureAwait(false);

        // Act
        await InsertMetricAsync(first, "metric-1").ConfigureAwait(false);

        // Assert
        (await CountMetricsAsync(first).ConfigureAwait(false)).Should().Be(1);
        (await CountMetricsAsync(second).ConfigureAwait(false)).Should().Be(0);
    }

    /// <summary>
    /// Tests that a row written through one connection is visible from another connection of the same manager.
    /// </summary>
    [Fact]
    public async Task GetConnection_ShouldShareInMemoryDataAcrossConnections()
    {
        // Arrange
        using var connectionManager = new SqliteConnectionManager(":memory:");
        await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false);

        // Act
        await InsertMetricAsync(connectionManager, "metric-1").ConfigureAwait(false);

        // Assert
        using var reader = connectionManager.GetConnection();
        await reader.OpenAsync().ConfigureAwait(false);
        using var command = reader.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM HealthMetric WHERE Id = 'metric-1';";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(false));
        count.Should().Be(1);
    }

    /// <summary>
    /// Tests that the in-memory database is destroyed once the manager is disposed.
    /// </summary>
    [Fact]
    public async Task Dispose_ShouldDestroyInMemoryDatabase()
    {
        // Arrange
        var connectionManager = new SqliteConnectionManager(":memory:");
        await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false);
        (await CountTablesAsync(connectionManager).ConfigureAwait(false)).Should().BeGreaterThan(0);

        // Act
        connectionManager.Dispose();
        SqliteConnection.ClearAllPools(); // Pooled connections would otherwise keep the memory database alive.

        // Assert
        (await CountTablesAsync(connectionManager).ConfigureAwait(false)).Should().Be(0);
    }

    /// <summary>
    /// Tests that calling InitializeDatabaseAsync twice succeeds and keeps existing data.
    /// </summary>
    [Fact]
    public async Task InitializeDatabaseAsync_CalledTwice_ShouldKeepExistingData()
    {
        // Arrange
        using var connectionManager = new SqliteConnectionManager(":memory:");
        await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false);
        await InsertMetricAsync(connectionManager, "metric-1").ConfigureAwait(false);

        // Act
        var act = async () => await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false);

        // Assert
        await act.Should().NotThrowAsync();
        (await CountMetricsAsync(connectionManager).ConfigureAwait(false)).Should().Be(1);
    }

    /// <summary>
    /// Tests that an in-memory database never reports a file on disk or a file size.
    /// </summary>
    [Fact]
    public async Task InMemoryDatabase_ShouldReportNoFileOrSize()
    {
        // Arrange
        using var connectionManager = new SqliteConnectionManager(":memory:");
        await connectionManager.InitializeDatabaseAsync().ConfigureAwait(false);

        // Act & Assert
        connectionManager.DatabaseExists().Should().BeFalse();
        connectionManager.GetDatabaseSize().Should().Be(0);
    }

    /// <summary>
    /// Tests that VerifyConnectionAsync returns false when the database file's directory does not exist,
    /// and that it does not create that directory.
    /// </summary>
    [Fact]
    public async Task VerifyConnectionAsync_ShouldReturnFalseForMissingDirectory()
    {
        // Arrange
        var missingDirectory = Path.Combine(_tempDirectory, "missing");
        var connectionManager = new SqliteConnectionManager(Path.Combine(missingDirectory, "test.db"));

        // Act
        var isConnected = await connectionManager.VerifyConnectionAsync().ConfigureAwait(false);

        // Assert
        isConnected.Should().BeFalse();
        Directory.Exists(missingDirectory).Should().BeFalse();
    }

    private static async Task InsertMetricAsync(SqliteConnectionManager connectionManager, string id)
    {
        using var connection = connectionManager.GetConnection();
        await connection.OpenAsync().ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = @"
            INSERT INTO HealthMetric (Id, RecordDate, MetricName, Value, Unit, CreatedUtc, ModifiedUtc)
            VALUES ($id, '2026-01-01', 'Steps', 10, 'count', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static Task<long> CountMetricsAsync(SqliteConnectionManager connectionManager) =>
        ExecuteCountAsync(connectionManager, "SELECT COUNT(*) FROM HealthMetric;");

    private static Task<long> CountTablesAsync(SqliteConnectionManager connectionManager) =>
        ExecuteCountAsync(connectionManager, "SELECT COUNT(*) FROM sqlite_master WHERE type='table';");

    private static async Task<long> ExecuteCountAsync(SqliteConnectionManager connectionManager, string sql)
    {
        using var connection = connectionManager.GetConnection();
        await connection.OpenAsync().ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(false));
    }
}

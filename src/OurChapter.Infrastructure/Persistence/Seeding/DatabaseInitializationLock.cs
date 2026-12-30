using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace OurChapter.Infrastructure.Persistence.Seeding;

// Coordinates concurrent database initialization (migrations and seeding) across
// separate IIS worker processes / application instances using SQL Server sp_getapplock
// on a dedicated, non-pooled connection so session lock ownership is deterministic
// and independent of EF Core transactions or execution strategies.
internal sealed class DatabaseInitializationLock : IAsyncDisposable
{
    private const string InitializationLockResource = "OurChapter:DatabaseInitialization";
    private const string CreationLockResourcePrefix = "OurChapter:DatabaseCreate:";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    private readonly SqlConnection connection;
    private readonly string resource;
    private bool released;

    private DatabaseInitializationLock(SqlConnection connection, string resource)
    {
        this.connection = connection;
        this.resource = resource;
    }

    public static async Task<DatabaseInitializationLock> AcquireAsync(
        OurChapterDbContext dbContext,
        bool allowCreateDatabase,
        string dataSource,
        string database,
        ILogger logger,
        CancellationToken ct,
        TimeSpan? timeout = null)
    {
        var lockTimeout = timeout ?? DefaultTimeout;
        var connectionString = dbContext.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Database connection string is not configured.");

        var targetBuilder = new SqlConnectionStringBuilder(connectionString)
        {
            Pooling = false
        };

        var targetConnection = new SqlConnection(targetBuilder.ConnectionString);
        try
        {
            await targetConnection.OpenAsync(ct);
        }
        catch (SqlException ex) when (ex.Number == 4060)
        {
            await targetConnection.DisposeAsync();

            if (!allowCreateDatabase)
            {
                throw new InvalidOperationException(
                    $"Database '{database}' on '{dataSource}' does not exist or cannot be opened while automatic migrations are disabled (DatabaseInitialization:ApplyMigrationsOnStartup = false).",
                    ex);
            }

            await EnsureDatabaseExistsUnderMasterLockAsync(
                dbContext,
                connectionString,
                dataSource,
                database,
                lockTimeout,
                logger,
                ct);

            targetConnection = new SqlConnection(targetBuilder.ConnectionString);
            try
            {
                await targetConnection.OpenAsync(ct);
            }
            catch
            {
                await targetConnection.DisposeAsync();
                throw;
            }
        }
        catch
        {
            await targetConnection.DisposeAsync();
            throw;
        }

        try
        {
            await AcquireAppLockAsync(targetConnection, InitializationLockResource, lockTimeout, dataSource, database, logger, ct);
            return new DatabaseInitializationLock(targetConnection, InitializationLockResource);
        }
        catch
        {
            await targetConnection.DisposeAsync();
            throw;
        }
    }

    private static async Task EnsureDatabaseExistsUnderMasterLockAsync(
        OurChapterDbContext dbContext,
        string targetConnectionString,
        string dataSource,
        string database,
        TimeSpan lockTimeout,
        ILogger logger,
        CancellationToken ct)
    {
        var masterBuilder = new SqlConnectionStringBuilder(targetConnectionString)
        {
            InitialCatalog = "master",
            Pooling = false
        };

        var createResource = CreationLockResourcePrefix + database.ToUpperInvariant();
        await using var masterConnection = new SqlConnection(masterBuilder.ConnectionString);
        await masterConnection.OpenAsync(ct);
        await AcquireAppLockAsync(masterConnection, createResource, lockTimeout, dataSource, "master", logger, ct);

        try
        {
            await using var existsCmd = masterConnection.CreateCommand();
            existsCmd.CommandText = "SELECT CASE WHEN DB_ID(@db) IS NULL THEN 0 ELSE 1 END";
            existsCmd.Parameters.Add(new SqlParameter("@db", SqlDbType.NVarChar, 128) { Value = database });
            var exists = Convert.ToInt32(await existsCmd.ExecuteScalarAsync(ct)) == 1;

            if (!exists)
            {
                logger.LogInformation(
                    "Target database {Database} on {DataSource} does not exist yet; creating database via EF Core before migrations.",
                    database,
                    dataSource);
                var creator = dbContext.Database.GetService<IRelationalDatabaseCreator>();
                await creator.CreateAsync(ct);

                // Clear stale connection pool entries that may have cached the pre-creation state.
                await using var poolRef = new SqlConnection(targetConnectionString);
                SqlConnection.ClearPool(poolRef);
            }
        }
        finally
        {
            await ReleaseAppLockBestEffortAsync(masterConnection, createResource);
        }
    }

    private static async Task AcquireAppLockAsync(
        SqlConnection connection,
        string resource,
        TimeSpan timeout,
        string dataSource,
        string database,
        ILogger logger,
        CancellationToken ct)
    {
        var timeoutMs = Math.Clamp((int)timeout.TotalMilliseconds, 0, int.MaxValue);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            DECLARE @result int;
            EXEC @result = sp_getapplock
                @Resource = @resource,
                @LockMode = N'Exclusive',
                @LockOwner = N'Session',
                @LockTimeout = @timeoutMs;
            SELECT @result;
            """;
        cmd.CommandTimeout = Math.Max(30, (int)Math.Ceiling(timeout.TotalSeconds) + 15);
        cmd.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });
        cmd.Parameters.Add(new SqlParameter("@timeoutMs", SqlDbType.Int) { Value = timeoutMs });

        int code;
        try
        {
            code = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        }
        catch (SqlException) when (ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            throw;
        }

        if (code >= 0)
        {
            return;
        }

        if (code == -1)
        {
            logger.LogError(
                "Timed out after {TimeoutSeconds}s waiting for database initialization lock ({Resource}) on {Database} ({DataSource}).",
                timeout.TotalSeconds,
                resource,
                database,
                dataSource);
            throw new TimeoutException(
                $"Timed out after {timeout.TotalSeconds:0.#}s waiting for database initialization lock on '{database}' ({dataSource}).");
        }

        logger.LogError(
            "Failed to acquire database initialization lock ({Resource}) on {Database} ({DataSource}); sp_getapplock returned {ResultCode}.",
            resource,
            database,
            dataSource,
            code);
        throw new InvalidOperationException(
            $"Failed to acquire database initialization lock on '{database}' ({dataSource}); sp_getapplock returned {code}.");
    }

    private static async Task ReleaseAppLockBestEffortAsync(SqlConnection connection, string resource)
    {
        if (connection.State != ConnectionState.Open)
        {
            return;
        }

        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "EXEC sp_releaseapplock @Resource = @resource, @LockOwner = N'Session';";
            cmd.CommandTimeout = 15;
            cmd.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });
            await cmd.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch
        {
            // Closing the dedicated non-pooled session connection releases any held session lock.
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (released)
        {
            return;
        }

        released = true;
        try
        {
            await ReleaseAppLockBestEffortAsync(connection, resource);
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }
}

using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OurChapter.Infrastructure.Options;
using OurChapter.Infrastructure.Persistence.Seeding;

namespace OurChapter.Infrastructure.Persistence;

internal sealed class DatabaseInitializationHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<DatabaseInitializationOptions> options,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<DatabaseInitializationHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (configuration.GetValue<bool>("RecoveryHold"))
        {
            throw new InvalidOperationException(
                "Database recovery hold is active. Reconcile privacy decisions and session revocations before database initialization.");
        }

        var settings = options.Value;
        var seeding = settings.Seeding ?? new DatabaseSeedingOptions();
        var applyMigrations = settings.ApplyMigrationsOnStartup;
        var applySeeding = settings.ApplySeedingOnStartup;

        if (!applyMigrations && !applySeeding)
        {
            logger.LogInformation(
                "Database initialization skipped for {EnvironmentName} because both DatabaseInitialization:ApplyMigrationsOnStartup and DatabaseInitialization:ApplySeedingOnStartup are disabled.",
                environment.EnvironmentName);
            return;
        }

        var runSeeding = applySeeding && seeding.AnyEnabled;
        if (!applyMigrations && !runSeeding)
        {
            logger.LogInformation(
                "Database initialization skipped for {EnvironmentName}: automatic migrations are disabled and all individual seeding groups are disabled.",
                environment.EnvironmentName);
            return;
        }

        var started = Stopwatch.StartNew();
        logger.LogInformation(
            "Database initialization started for {EnvironmentName}. Automatic migrations: {MigrationsEnabled}. Automatic seeding: {SeedingEnabled}.",
            environment.EnvironmentName,
            applyMigrations,
            applySeeding);

        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var (dataSource, database) = DescribeConnection(dbContext);

        try
        {
            await using var initLock = await DatabaseInitializationLock.AcquireAsync(
                dbContext,
                allowCreateDatabase: applyMigrations,
                dataSource,
                database,
                logger,
                cancellationToken);

            var compiledMigrations = dbContext.Database.GetMigrations().ToArray();
            var pendingMigrations = (await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).ToArray();

            logger.LogInformation(
                "Database target resolved for {EnvironmentName}. Server: {DataSource}. Database: {Database}. Compiled migrations: {CompiledCount}. Pending migrations: {PendingCount}.",
                environment.EnvironmentName,
                dataSource,
                database,
                compiledMigrations.Length,
                pendingMigrations.Length);

            if (applyMigrations)
            {
                if (pendingMigrations.Length > 0)
                {
                    logger.LogInformation(
                        "Automatic migrations enabled. Applying {PendingCount} pending migration(s) to {Database} on {DataSource}.",
                        pendingMigrations.Length,
                        database,
                        dataSource);

                    await dbContext.Database.MigrateAsync(cancellationToken);

                    logger.LogInformation(
                        "Database migrations completed for {Database} on {DataSource} ({AppliedCount} migration(s) applied).",
                        database,
                        dataSource,
                        pendingMigrations.Length);
                }
                else
                {
                    logger.LogInformation(
                        "Database schema is up to date for {Database} on {DataSource}; no pending migrations to apply.",
                        database,
                        dataSource);
                }
            }
            else if (runSeeding)
            {
                logger.LogInformation(
                    "Automatic migrations disabled; validating database schema compatibility for {Database} on {DataSource} before seeding.",
                    database,
                    dataSource);

                await EnsureSchemaCompatibleForSeedingAsync(dbContext, pendingMigrations, dataSource, database, cancellationToken);
            }

            if (runSeeding)
            {
                var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
                await seeder.SeedAsync(seeding, cancellationToken);
            }
            else if (applySeeding)
            {
                logger.LogInformation("Database seeding skipped because all individual seed groups are disabled.");
            }
            else
            {
                logger.LogInformation(
                    "Automatic database seeding skipped because DatabaseInitialization:ApplySeedingOnStartup is disabled.");
            }

            logger.LogInformation(
                "Database initialization completed successfully for {Database} on {DataSource} in {ElapsedMs} ms.",
                database,
                dataSource,
                started.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "Database initialization was canceled for {Database} on {DataSource} after {ElapsedMs} ms.",
                database,
                dataSource,
                started.ElapsedMilliseconds);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Database initialization failed for {Database} on {DataSource} after {ElapsedMs} ms. Application startup will stop.",
                database,
                dataSource,
                started.ElapsedMilliseconds);
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task EnsureSchemaCompatibleForSeedingAsync(
        OurChapterDbContext dbContext,
        string[] pendingMigrations,
        string dataSource,
        string database,
        CancellationToken ct)
    {
        if (!await dbContext.Database.CanConnectAsync(ct))
        {
            throw new InvalidOperationException(
                $"Database '{database}' on '{dataSource}' is not accessible while automatic migrations are disabled.");
        }

        if (pendingMigrations.Length > 0)
        {
            throw new InvalidOperationException(
                $"Database '{database}' on '{dataSource}' is incompatible with automatic seeding because {pendingMigrations.Length} EF Core migration(s) are pending ({string.Join(", ", pendingMigrations)}) while DatabaseInitialization:ApplyMigrationsOnStartup is disabled. Apply pending migrations before enabling seeding.");
        }

        var requiredTablesPresent = await dbContext.Database.SqlQueryRaw<int>("""
            SELECT CASE WHEN
                OBJECT_ID(N'[identity].[AspNetUsers]', N'U') IS NOT NULL AND
                OBJECT_ID(N'[identity].[AspNetUserClaims]', N'U') IS NOT NULL AND
                OBJECT_ID(N'[administration].[Catalog]', N'U') IS NOT NULL AND
                OBJECT_ID(N'[system].[DatabaseSeeds]', N'U') IS NOT NULL
            THEN 1 ELSE 0 END AS [Value]
            """).SingleAsync(ct);

        if (requiredTablesPresent != 1)
        {
            throw new InvalidOperationException(
                $"Database '{database}' on '{dataSource}' is missing required schema tables for automatic seeding while DatabaseInitialization:ApplyMigrationsOnStartup is disabled.");
        }
    }

    private static (string DataSource, string Database) DescribeConnection(OurChapterDbContext dbContext)
    {
        var connection = dbContext.Database.GetDbConnection();
        if (connection is SqlConnection sqlConnection && !string.IsNullOrWhiteSpace(sqlConnection.ConnectionString))
        {
            var builder = new SqlConnectionStringBuilder(sqlConnection.ConnectionString);
            return (builder.DataSource, builder.InitialCatalog);
        }

        return (connection.DataSource, connection.Database);
    }
}

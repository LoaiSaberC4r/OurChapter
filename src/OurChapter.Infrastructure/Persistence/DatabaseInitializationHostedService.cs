using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OurChapter.Infrastructure.Options;

namespace OurChapter.Infrastructure.Persistence;

internal sealed class DatabaseInitializationHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<DatabaseInitializationOptions> options,
    IHostEnvironment environment,
    ILogger<DatabaseInitializationHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.ApplyMigrationsOnStartup)
        {
            logger.LogInformation(
                "Automatic database migrations skipped for {EnvironmentName} because DatabaseInitialization:ApplyMigrationsOnStartup is disabled.",
                environment.EnvironmentName);
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var (dataSource, database) = DescribeConnection(dbContext);

        try
        {
            var compiledMigrations = dbContext.Database.GetMigrations().ToArray();
            var pendingMigrations = (await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).ToArray();

            logger.LogInformation(
                "Database initialization resolved for {EnvironmentName}. Server: {DataSource}. Database: {Database}. Compiled migrations: {CompiledCount}. Pending migrations: {PendingCount}.",
                environment.EnvironmentName,
                dataSource,
                database,
                compiledMigrations.Length,
                pendingMigrations.Length);

            if (pendingMigrations.Length == 0)
            {
                logger.LogInformation(
                    "Database {Database} on {DataSource} is already up to date; no pending migrations to apply.",
                    database,
                    dataSource);
                return;
            }

            logger.LogInformation(
                "Applying {PendingCount} pending database migration(s) to {Database} on {DataSource}.",
                pendingMigrations.Length,
                database,
                dataSource);

            await dbContext.Database.MigrateAsync(cancellationToken);

            logger.LogInformation(
                "Automatic database migrations completed for {Database} on {DataSource} ({AppliedCount} migration(s) applied).",
                database,
                dataSource,
                pendingMigrations.Length);
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Automatic database migration failed for {Database} on {DataSource}. Application startup will stop.",
                database,
                dataSource);
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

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

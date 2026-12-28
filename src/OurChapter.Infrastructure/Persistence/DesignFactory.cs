using Microsoft.EntityFrameworkCore.Design;
namespace OurChapter.Infrastructure.Persistence;

public sealed class DesignFactory : IDesignTimeDbContextFactory<OurChapterDbContext>
{
    public OurChapterDbContext CreateDbContext(string[] args)
    {
        using var config = BackendConfiguration.CreateHostBuilder(args).Configuration;
        var database = BackendConfiguration.RequireDatabase(config.GetConnectionString("Database"));
        return new(new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(database).Options);
    }
}

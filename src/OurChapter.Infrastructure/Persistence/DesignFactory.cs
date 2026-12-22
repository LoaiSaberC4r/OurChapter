using Microsoft.EntityFrameworkCore.Design;
namespace OurChapter.Infrastructure.Persistence;

public sealed class DesignFactory : IDesignTimeDbContextFactory<OurChapterDbContext>
{
    public OurChapterDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(
            Environment.GetEnvironmentVariable("ConnectionStrings__Database") ??
            @"Server=(localdb)\MSSQLLocalDB;Database=OurChapterDev;Integrated Security=true;Encrypt=Optional").Options);
}

namespace OurChapter.Infrastructure.Options;

public sealed class DatabaseInitializationOptions
{
    public const string SectionName = "DatabaseInitialization";

    public bool ApplyMigrationsOnStartup { get; set; }

    public bool ApplySeedingOnStartup { get; set; }

    public DatabaseSeedingOptions Seeding { get; set; } = new();
}

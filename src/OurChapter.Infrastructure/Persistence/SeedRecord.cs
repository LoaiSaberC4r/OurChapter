namespace OurChapter.Infrastructure.Persistence;

public sealed class SeedRecord
{
    public required string Key { get; init; }

    public required string Group { get; init; }

    public Guid? TargetId { get; init; }

    public string? Metadata { get; init; }

    public DateTimeOffset AppliedAtUtc { get; init; }
}

namespace OurChapter.Domain;

public sealed class Rule(string code, int status = 400) : Exception(code)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
    public static void Require(bool ok, string code = "invalid", int status = 400)
    {
        if (!ok) throw new Rule(code, status);
    }
    public static string Text(string? value, int max)
    {
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max);
        return value!.Trim();
    }
    public static T Found<T>(T? value) where T : class => value ?? throw new Rule("missing", 404);
}

public interface ITenant { Guid SpaceId { get; } }
public abstract class Entity
{
    public Guid Id { get; protected init; } = Guid.CreateVersion7();
}
public abstract class Versioned : Entity
{
    public int Version { get; protected set; } = 1;
    public void Expect(int version) => Rule.Require(Version == version, "conflict", 409);
    protected void Advance(int version) { Expect(version); Version++; }
}
public sealed record Changed(Guid SpaceId, Guid Resource, int Version, string Kind);

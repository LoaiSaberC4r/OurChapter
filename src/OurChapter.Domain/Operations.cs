namespace OurChapter.Domain;

public sealed class Operation : Versioned, ITenant
{
    public Guid SpaceId { get; init; }
    public Guid UserId { get; init; }
    public Guid Key { get; init; }
    public required string Kind { get; init; }
    public required string Fingerprint { get; init; }
    public string? Parameters { get; set; }
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset? Expires { get; init; }
    public string? Output { get; private set; }
    public Guid? Result { get; private set; }
    public int? ResultVersion { get; private set; }
    public void Publish(string value)
    {
        Rule.Require(Output == null && Result == null, "operation.conflict", 409);
        Output = value;
        Version++;
    }
    public void Map(int version, string values)
    {
        Rule.Require(Kind == "preview" && Result == null, "conflict", 409);
        Advance(version);
        Parameters = values;
    }
    public void Finish(Guid id, int version)
    {
        Rule.Require(Result == null, "operation.conflict", 409);
        Result = id; ResultVersion = version; Version++;
    }
}
public sealed class OperationItem : Entity, ITenant
{
    public Guid SpaceId { get; init; }
    public Guid OperationId { get; init; }
    public Guid Source { get; init; }
    public int Expected { get; init; }
    public string? Input { get; init; }
    public string? Outcome { get; private set; }
    public Guid? Result { get; private set; }
    public int? ResultVersion { get; private set; }
    public void Record(string outcome, Guid? result = null, int? version = null)
    {
        Rule.Require(Outcome == null, "conflict", 409);
        Outcome = outcome; Result = result; ResultVersion = version;
    }
}

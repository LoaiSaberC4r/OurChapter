namespace OurChapter.Application.Journey;

public sealed record Subscribe(string Endpoint, string P256dh, string Auth);
public interface IPush
{
    Task<Receipt> OptIn(Subscribe input, CancellationToken ct);
    Task OptOut(Guid id, CancellationToken ct);
}

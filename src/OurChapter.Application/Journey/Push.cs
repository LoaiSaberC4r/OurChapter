namespace OurChapter.Application.Journey;

public sealed record Subscribe(string Endpoint, string P256dh, string Auth);
public sealed record PushConfiguration(string? PublicKey);
public interface IPush
{
    PushConfiguration Configuration();
    Task<Receipt> OptIn(Subscribe input, CancellationToken ct);
    Task<Receipt> Reconcile(Subscribe input, CancellationToken ct);
    Task OptOut(Guid id, CancellationToken ct);
}

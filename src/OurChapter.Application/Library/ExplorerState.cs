namespace OurChapter.Application.Library;

// Immutable private navigation state. A reference alone never grants access.
public interface IExplorerState
{
    Receipt Remember(Explore filter);
    Task<Explore> Restore(Guid id, CancellationToken ct);
}

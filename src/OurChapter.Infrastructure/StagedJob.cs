using OurChapter.Infrastructure.Media;

namespace OurChapter.Infrastructure;

// A scoped worker prepares private output without holding a database transaction.
// Only the current lease owner can promote a completed set of files.
public abstract class StagedJob(PrivateStorage storage) : IJobHandler
{
    protected PrivateStorage Files { get; } = storage;
    private readonly Dictionary<string, Guid> pending = [];
    public abstract string Kind { get; }
    public abstract Task Run(Job job, CancellationToken ct);
    public abstract Task<bool> Complete(Job job, CancellationToken ct);

    protected Guid Stage(string variant)
    {
        var key = Guid.NewGuid();
        pending.Add(variant, key);
        return key;
    }

    internal void Promote(Guid target)
    {
        var promoted = new List<string>();
        try
        {
            foreach (var (variant, key) in pending)
            {
                File.Move(Files.FilePath(key, "tmp"), Files.FilePath(target, variant), true);
                promoted.Add(variant);
            }
        }
        catch
        {
            // Still inside the transaction. A retry can reconstruct these from the retained input.
            foreach (var variant in promoted) Files.Remove(target, variant);
            throw;
        }
    }

    internal void Discard()
    {
        foreach (var key in pending.Values) Files.Remove(key, "tmp");
        pending.Clear();
    }
}

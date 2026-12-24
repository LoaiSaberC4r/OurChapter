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

    internal async Task<List<Artifact>> Prepare(OurChapterDbContext db, Job job, DateTimeOffset now, CancellationToken ct)
    {
        var records = new List<Artifact>();
        foreach (var (variant, key) in pending)
        {
            await using var file = Files.Read(key, "tmp");
            records.Add(new Artifact
            {
                JobId = job.Id,
                Lease = job.Lease!.Value,
                Target = job.Target,
                Temporary = key,
                Variant = variant,
                Created = now,
                Bytes = file.Length,
                Digest = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(file, ct))
            });
        }
        // Persist the intent before any rename. Published is committed with the resource and job.
        db.Artifacts.AddRange(records);
        await db.SaveChangesAsync(ct);
        return records;
    }

    internal void Promote(Guid target)
    {
        var promoted = new List<string>();
        try
        {
            foreach (var (variant, key) in pending)
            {
                var path = Files.FilePath(target, variant);
                // A previous lease may have died after rename. The guarded completion
                // checks the target is still unpublished before replacing those bytes.
                File.Move(Files.FilePath(key, "tmp"), path, true);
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

using System.Text.Json;

namespace OurChapter.Application.Books;

// Versioned server-only history format. Every patch replaces one page in a
// contiguous run after a complete checkpoint. Only unchanged manifests qualify.
// Draft, final, reopen, undo, redo, structural and V1 revisions stay self-contained.
public static class RevisionHistory
{
    public const int MaxPatches = 63;
    private const string Prefix = "{\"PageDelta\":";
    private sealed record Patch(int PageDelta, int Checkpoint, int Position, Canvas Page);

    public static bool IsPatch(string json) => json.StartsWith(Prefix, StringComparison.Ordinal);

    private static Patch Decode(string json)
    {
        var patch = Found(JsonSerializer.Deserialize<Patch>(json));
        Require(patch.PageDelta == 1 && patch.Checkpoint > 0 && patch.Page != null, "history.conflict", 409);
        return patch;
    }

    // Search every stored checkpoint and replacement once for dependencies.
    // A carried-over asset always occurs in an earlier record of this book.
    public static IEnumerable<Guid> StoredMedia(string json) =>
        (IsPatch(json) ? new Design("", [Decode(json).Page]) : Design.Parse(json)).MediaIds();

    private static bool SameSlot(Canvas a, Canvas b) =>
        a.Id == b.Id && a.Schema == 2 && b.Schema == 2 && a.Width == b.Width && a.Height == b.Height &&
        a.Chapter == b.Chapter && a.Details?.CoverSide == b.Details?.CoverSide &&
        a.Details?.ChapterId == b.Details?.ChapterId && a.Details?.Spread == b.Details?.Spread;

    internal static async Task<Revision> Compact(IStore db, Revision revision, Design previous,
        int position, Canvas replacement, CancellationToken ct)
    {
        if (revision.Action != "save" || previous.Binding == null ||
            position < 0 || position >= previous.Pages.Length ||
            !SameSlot(previous.Pages[position], replacement)) return revision;
        // Filtering withdrawn media may have changed unrelated pages. In that
        // case write a checkpoint rather than resurrect content in a later replay.
        var pages = (Canvas[])previous.Pages.Clone();
        pages[position] = replacement;
        if (JsonSerializer.Serialize(previous with { Pages = pages }) != revision.Snapshot) return revision;
        var first = Math.Max(1, revision.Number - MaxPatches);
        var window = await db.Revisions.AsNoTracking()
            .Where(r => r.SpaceId == revision.SpaceId && r.BookId == revision.BookId &&
                r.Number >= first && r.Number < revision.Number)
            .OrderByDescending(r => r.Number).Select(r => new { r.Number, Delta = r.Snapshot.StartsWith(Prefix) })
            .ToListAsync(ct);
        var checkpoint = 0;
        var expected = revision.Number - 1;
        foreach (var prior in window)
        {
            if (prior.Number != expected--) return revision;
            if (prior.Delta) continue;
            checkpoint = prior.Number;
            break;
        }
        if (checkpoint == 0) return revision;
        var json = JsonSerializer.Serialize(new Patch(1, checkpoint, position, replacement));
        return json.Length < revision.Snapshot.Length ? revision with { Snapshot = json } : revision;
    }

    // Streams revision exports in order without one database round trip per edit.
    public sealed class Replay
    {
        private Design? current;
        private int checkpoint;
        private int last;

        public Design Add(int number, string json)
        {
            if (!IsPatch(json))
            {
                current = Design.Parse(json);
                checkpoint = number;
            }
            else
            {
                var patch = Decode(json);
                var prior = Found(current);
                Require(patch.Checkpoint == checkpoint && last + 1 == number && number - checkpoint <= MaxPatches &&
                    patch.Position >= 0 && patch.Position < prior.Pages.Length &&
                    SameSlot(prior.Pages[patch.Position], patch.Page), "history.conflict", 409);
                var pages = (Canvas[])prior.Pages.Clone();
                pages[patch.Position] = patch.Page;
                current = prior with { Pages = pages };
            }
            last = number;
            return current;
        }
    }

    public static async Task<Design> Read(IStore db, Guid space, Guid book, int number, string json, CancellationToken ct)
    {
        if (!IsPatch(json)) return Design.Parse(json);
        var start = Decode(json).Checkpoint;
        Require(number > start && number - start <= MaxPatches, "history.conflict", 409);
        var replay = new Replay();
        var previous = db.Revisions.AsNoTracking().Where(r => r.SpaceId == space && r.BookId == book &&
            r.Number >= start && r.Number < number).OrderBy(r => r.Number).Select(r => new { r.Number, r.Snapshot });
        await foreach (var row in previous.AsAsyncEnumerable().WithCancellation(ct))
            replay.Add(row.Number, row.Snapshot);
        return replay.Add(number, json);
    }
}

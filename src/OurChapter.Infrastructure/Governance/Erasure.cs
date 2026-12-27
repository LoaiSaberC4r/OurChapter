using OurChapter.Infrastructure.Media;

namespace OurChapter.Infrastructure.Governance;

// SQL erasure commits an independent, retryable cleanup instruction for each object.
// The remaining account and space IDs are tombstones for historical relationships.
internal sealed class Erasure(OurChapterDbContext db, TimeProvider time)
{
    public async Task Remove(Job job, CancellationToken ct)
    {
        var personal = job.Kind == "erase-account";
        var user = job.UserId;
        var space = job.SpaceId;
        Require(!await db.Jobs.AnyAsync(j => j.Kind == "backup" && j.Lease != null && !j.Done, ct), "backup.active", 409);
        if (personal)
        {
            var account = Found(await db.Users.SingleOrDefaultAsync(a => a.Id == user && a.Id == job.Target && a.ErasureRequested, ct));
            Require(!await db.Sessions.AnyAsync(s => s.UserId == user && !s.Revoked, ct), "denied", 403);
            await db.EmailOutboxMessages.Where(x => x.RecipientEmail == account.Email).ExecuteDeleteAsync(ct);
            await db.Invitations.Where(x => x.Email == account.NormalizedEmail).ExecuteDeleteAsync(ct);
            await db.UserClaims.Where(x => x.UserId == user).ExecuteDeleteAsync(ct);
            await db.UserTokens.Where(x => x.UserId == user).ExecuteDeleteAsync(ct);
            await db.Set<Journey.Subscription>().Where(x => x.UserId == user).ExecuteDeleteAsync(ct);
            await db.Set<LiveMember>().Where(x => x.UserId == user).ExecuteDeleteAsync(ct);
            await db.Refreshes.Where(x => db.Sessions.Any(s => s.Id == x.SessionId && s.UserId == user)).ExecuteDeleteAsync(ct);
            await db.Sessions.Where(x => x.UserId == user).ExecuteDeleteAsync(ct);
            await db.Challenges.Where(x => x.UserId == user).ExecuteDeleteAsync(ct);
            await db.Notices.Where(x => x.UserId == user).ExecuteDeleteAsync(ct);
            await db.Interactions.IgnoreQueryFilters(["ActorVisibility"]).Where(i => i.UserId == user && i.Kind == "favorite").ExecuteDeleteAsync(ct);
            await db.Capsules.IgnoreQueryFilters(["ActorVisibility"]).Where(c => c.Author == user && !c.Sealed).ExecuteDeleteAsync(ct);
            account.DisplayName = "";
            account.Email = account.NormalizedEmail = account.PhoneNumber = account.PasswordHash = null;
            account.UserName = account.NormalizedUserName = "ERASED_" + account.Id.ToString("N");
            account.SecurityStamp = Guid.NewGuid().ToString();
            account.EmailConfirmed = account.TwoFactorEnabled = account.NotifyEmail = false;
            account.Language = "en"; account.Zone = "UTC"; account.Muted = [];
        }
        else
        {
            Require(space.HasValue && await db.Deletions.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(d => d.Id == job.Target &&
                d.SpaceId == space && d.Target == space && d.Kind == "space" && d.Closed && d.State == "restricted", ct) &&
                await db.Approvals.CountAsync(x => x.RequestId == job.Target && db.Members.Any(m => m.SpaceId == space && m.UserId == x.UserId), ct) == 2,
                "deletion.approval", 403);
            var row = Found(await db.Spaces.SingleOrDefaultAsync(s => s.Id == space && s.Restricted, ct));
            row.Erase();
            await db.ReadingRooms.Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Bookmarks.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.BookElementKeys.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.BookPages.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Revisions.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Books.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Qr.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Interactions.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Notices.Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.MemoryTags.Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Tags.Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Set<MemoryCategory>().IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Set<MemoryPhoto>().IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Categories.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
            await db.Invitations.Where(x => x.SpaceId == space).ExecuteDeleteAsync(ct);
        }
        var capsules = db.Capsules.IgnoreQueryFilters(["ActorVisibility"]);
        var assets = db.Assets.IgnoreQueryFilters(["ActorVisibility"]).Where(a => personal
            ? a.UserId == user && a.SpaceId == null && (a.CapsuleId == null || !capsules.Any(c => c.Id == a.CapsuleId && c.Sealed))
            : a.SpaceId == space || a.CapsuleId != null && capsules.Any(c => c.SpaceId == space && c.Id == a.CapsuleId));
        var keys = await assets.Select(x => x.Id).ToListAsync(ct);
        var operations = db.Operations.Where(o => personal ? o.UserId == user : o.SpaceId == space);
        var previewKeys = await operations.Where(o => o.Kind == "derivatives" && o.Result != null && keys.Contains(o.Result.Value))
            .Select(o => o.Id).ToListAsync(ct);
        var chunks = db.Chunks.Where(c => keys.Contains(c.AssetId));
        var parts = await chunks.Select(x => x.Key).ToListAsync(ct);
        await chunks.ExecuteDeleteAsync(ct);
        await assets.ExecuteDeleteAsync(ct);
        if (!personal) await capsules.Where(c => c.SpaceId == space).ExecuteDeleteAsync(ct);
        var exports = db.Publications.Where(p => personal ? p.UserId == user : p.SpaceId == space);
        var publications = await exports.Select(x => x.Id).ToListAsync(ct);
        await exports.ExecuteDeleteAsync(ct);
        await db.OperationItems.Where(i => operations.Any(o => o.Id == i.OperationId)).ExecuteDeleteAsync(ct);
        var staged = db.Set<StagedPart>().Where(p => operations.Any(o => o.Id == p.Preview));
        parts.AddRange(await staged.Where(p => !db.Chunks.Any(c => c.Key == p.Id)).Select(x => x.Id).ToListAsync(ct));
        await staged.ExecuteDeleteAsync(ct);
        await operations.ExecuteDeleteAsync(ct);
        await db.Set<SavedSearch>().Where(x => personal ? x.UserId == user : x.SpaceId == space).ExecuteDeleteAsync(ct);
        await db.Set<DailyUsage>().Where(x => personal ? x.UserId == user : x.SpaceId == space).ExecuteDeleteAsync(ct);
        var objects = keys.Concat(parts).Concat(previewKeys).Concat(publications).Distinct().ToArray();
        var existing = await db.Jobs.Where(j => j.Kind == "dispose-object" && objects.Contains(j.Target)).Select(j => j.Target).ToListAsync(ct);
        foreach (var key in objects.Except(existing))
            db.Jobs.Add(new Job { Kind = "dispose-object", Target = key, UserId = user, SpaceId = space, Due = time.GetUtcNow() });
        db.Audits.Add(new Audit { UserId = user, Target = job.Target, Action = job.Kind + ".completed", At = time.GetUtcNow() });
    }
}

internal sealed class RemoveAccount(Erasure service) : IJobHandler
{
    public string Kind => "erase-account";
    public Task Run(Job job, CancellationToken ct) => service.Remove(job, ct);
}
internal sealed class RemoveSpace(Erasure service) : IJobHandler
{
    public string Kind => "erase-space";
    public Task Run(Job job, CancellationToken ct) => service.Remove(job, ct);
}
internal sealed class DisposeObject(OurChapterDbContext db, IPrivateVolume files) : IJobHandler
{
    public string Kind => "dispose-object";
    public async Task Run(Job job, CancellationToken ct)
    {
        Require(!await db.Jobs.AnyAsync(j => j.Kind == "backup" && j.Lease != null && !j.Done, ct) &&
            !await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(a => a.Id == job.Target && a.State != "withdrawn" || a.PreviewKey == job.Target, ct) &&
            !await db.Chunks.AnyAsync(c => c.Key == job.Target, ct) && !await db.Publications.AnyAsync(p => p.Id == job.Target, ct),
            "dependency", 409);
        foreach (var variant in new[] { "part", "original", "thumb", "sample", "play", "print", "small", "preview", "zip", "pdf" })
            files.Remove(job.Target, variant);
        await db.Artifacts.Where(a => a.Target == job.Target).ExecuteDeleteAsync(ct);
    }
}

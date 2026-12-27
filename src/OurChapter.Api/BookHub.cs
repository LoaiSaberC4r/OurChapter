using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using OurChapter.Application;
using OurChapter.Application.Books;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Persistence;
using OurChapter.Domain;
namespace OurChapter.Api;

public sealed record Subscription(Guid User, Guid Session, Guid Space, Guid Book, bool Memory = false);
public sealed class Presence
{
    internal ConcurrentDictionary<(Guid Space, Guid Book), Reading> Rooms { get; } = new();
    internal ConcurrentDictionary<string, Pointer> Pointers { get; } = new();
    public Guid Instance { get; } = Guid.NewGuid();
    public ConcurrentDictionary<string, (int Version, int People)> Seen { get; } = new();
    public ConcurrentDictionary<string, Subscription> Active { get; } = new();
}

public sealed record Pointer(Guid Page, Guid? Element, double X, double Y, DateTimeOffset At);
public sealed record ReadingView(Reading Room, bool Host, bool Controls);

public sealed class BookHub(Access access, Actor actor, OurChapterDbContext db, Presence presence, LiveChanges updates, TimeProvider clock) : Hub
{
    // One authenticated stream per workspace. Cursors stay server-side. The
    // client re-reads authorized resources, including after a new subscription.
    public async IAsyncEnumerable<int> WatchSpace([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var user = Guid.Parse(Context.User!.FindFirstValue("sub")!);
        var session = Guid.Parse(Context.User!.FindFirstValue("sid")!);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.ConnectionAborted);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(4));
        var ct = stop.Token;
        Guid? space = null;
        (Guid? Audit, Guid? Notice, int Unread, int Available)? previous = null;
        do
        {
            if (!await access.Bind(user, session, ct) || actor.Tenant == null || space != null && space != actor.Tenant) yield break;
            space = actor.Space;
            var audits = db.Audits.Where(a => a.SpaceId == space &&
                    (a.Action.StartsWith("shared.") || a.UserId == user && a.Action.StartsWith("person.")))
                .OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Select(a => (Guid?)a.Id);
            var notices = db.Notices.Where(x => x.UserId == user && (x.SpaceId == space || x.SpaceId == Guid.Empty) &&
                !actor.Muted.Contains(x.Kind == "capsule-author" ? "capsule" : x.Kind));
            var now = clock.GetUtcNow();
            var capsules = db.Capsules.Where(c => c.SpaceId == space && c.Sealed && c.Opens <= now &&
                (c.Recipient == user || c.Both && c.Author == user));
            // One snapshot query for the four cursors. Bind still runs on every tick.
            var snapshot = await db.Members.Where(m => m.UserId == user && m.SpaceId == space)
                .Select(m => new
                {
                    Audit = audits.FirstOrDefault(),
                    Notice = notices.OrderByDescending(n => n.At).ThenByDescending(n => n.Id).Select(n => (Guid?)n.Id).FirstOrDefault(),
                    Unread = notices.Count(n => !n.Read),
                    Available = capsules.Count()
                }).SingleOrDefaultAsync(ct);
            if (snapshot == null) yield break;
            var state = (snapshot.Audit, snapshot.Notice, snapshot.Unread, snapshot.Available);
            if (previous != state) yield return snapshot.Unread;
            previous = state;
        } while (await timer.WaitForNextTickAsync(ct));
    }

    public async IAsyncEnumerable<int> WatchNotifications([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var user = Guid.Parse(Context.User!.FindFirstValue("sub")!);
        var session = Guid.Parse(Context.User!.FindFirstValue("sid")!);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.ConnectionAborted);
        var previous = -1;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            if (!await access.Bind(user, session, stop.Token)) yield break;
            var count = await db.Notices.CountAsync(x => x.UserId == user && (x.SpaceId == actor.Tenant || x.SpaceId == Guid.Empty) && !x.Read &&
                !actor.Muted.Contains(x.Kind == "capsule-author" ? "capsule" : x.Kind), stop.Token);
            if (count != previous) yield return count;
            previous = count;
        } while (await timer.WaitForNextTickAsync(stop.Token));
    }
    public Task<int> Subscribe(Guid book) => Join(book, false);
    public Task<int> SubscribeMemory(Guid memory) => Join(memory, true);
    private async Task<int> Join(Guid book, bool memory)
    {
        var user = Guid.Parse(Context.User!.FindFirstValue("sub")!);
        var session = Guid.Parse(Context.User!.FindFirstValue("sid")!);
        if (!await access.Bind(user, session, Context.ConnectionAborted) || actor.Tenant == null ||
           !await Application.Publishing.Publishing.Available(db, actor.Space, memory ? "memory" : "book", book, Context.ConnectionAborted))
            throw new HubException("denied");
        await Leave();
        var version = memory
            ? await db.Memories.Where(x => x.SpaceId == actor.Space && x.Id == book && x.Deleted == null).Select(x => x.Version).SingleAsync(Context.ConnectionAborted)
            : await db.Books.Where(x => x.SpaceId == actor.Space && x.Id == book && x.Deleted == null).Select(x => x.Version).SingleAsync(Context.ConnectionAborted);
        db.Add(new LiveMember
        {
            Instance = presence.Instance,
            Connection = Context.ConnectionId,
            Session = session,
            UserId = user,
            SpaceId = actor.Space,
            Target = book,
            Memory = memory,
            Expires = clock.GetUtcNow().AddSeconds(30)
        });
        await db.SaveChangesAsync(Context.ConnectionAborted);
        presence.Seen[Context.ConnectionId] = (version, 0);
        var current = new Subscription(user, session, actor.Space, book, memory);
        presence.Active[Context.ConnectionId] = current;
        return await updates.Joined(current, Context.ConnectionAborted);
    }
    private async Task<Subscription> AuthorizedBook()
    {
        var ct = Context.ConnectionAborted;
        if (!presence.Active.TryGetValue(Context.ConnectionId, out var current) || current.Memory ||
            !await access.Bind(current.User, current.Session, ct) || actor.Tenant != current.Space ||
            !await db.Books.AnyAsync(b => b.Id == current.Book && b.SpaceId == current.Space && b.Deleted == null, ct))
            throw new HubException("denied");
        return current;
    }

    public async Task<Pointer?> Point(Guid page, Guid? element, double x, double y)
    {
        var member = await AuthorizedBook();
        var now = clock.GetUtcNow();
        if (x is >= 0 and <= 1 && y is >= 0 and <= 1 &&
            (!presence.Pointers.TryGetValue(Context.ConnectionId, out var last) || last.At.AddMilliseconds(200) < now))
            presence.Pointers[Context.ConnectionId] = new(page, element, x, y, now);
        return presence.Pointers.Where(p => p.Value.At.AddSeconds(5) > now && presence.Active.TryGetValue(p.Key, out var other)
            && other.Space == member.Space && other.Book == member.Book && !other.Memory && other.User != member.User)
            .OrderByDescending(p => p.Value.At).Select(p => p.Value).FirstOrDefault();
    }

    public async Task<ReadingView?> ReadTogether(string action, Guid? session, int revision, Guid? page, int sequence)
    {
        var member = await AuthorizedBook();
        var key = (member.Space, member.Book);
        var ct = Context.ConnectionAborted;
        var now = clock.GetUtcNow();
        foreach (var stale in presence.Rooms.Where(p => p.Value.Until <= now)) presence.Rooms.TryRemove(stale);
        presence.Rooms.TryGetValue(key, out var room);
        if (room != null && (room.Host != member.User && room.Guest != member.User || room.Until <= now))
            throw new HubException("denied");
        if (action != "state")
        {
            if (action is "turn" or "invite")
            {
                var number = room?.Revision ?? revision;
                var snapshot = await db.Revisions.AsNoTracking().Where(r => r.SpaceId == member.Space &&
                    r.BookId == member.Book && r.Number == number).Select(r => r.Snapshot).SingleOrDefaultAsync(ct);
                if (snapshot == null || !Design.Parse(snapshot).Pages.Any(p => p.Id == page)) throw new HubException("denied");
            }
            if (action == "invite" && room == null && page.HasValue)
            {
                var guest = await db.Members.Where(m => m.SpaceId == member.Space && m.UserId != member.User)
                    .Select(m => (Guid?)m.UserId).SingleOrDefaultAsync(ct);
                if (!guest.HasValue) throw new HubException("denied");
                room = new(Guid.NewGuid(), member.User, guest.Value, revision, page.Value, now.AddMinutes(5), member.User);
                if (!presence.Rooms.TryAdd(key, room)) throw new HubException("conflict");
                db.Notices.Add(new Notice { UserId = guest.Value, SpaceId = member.Space, Resource = member.Book,
                    Kind = "book", Source = room.Id, At = now });
                try { await db.SaveChangesAsync(ct); }
                catch
                {
                    presence.Rooms.TryRemove(new KeyValuePair<(Guid, Guid), Reading>(key, room));
                    throw;
                }
            }
            else
            {
                if (room == null || room.Id != session) throw new HubException("conflict");
                var next = room.Apply(member.User, action, page, sequence, now);
                if (next == null)
                {
                    if (!presence.Rooms.TryRemove(new KeyValuePair<(Guid, Guid), Reading>(key, room))) throw new HubException("conflict");
                }
                else if (!presence.Rooms.TryUpdate(key, next, room)) throw new HubException("conflict");
                room = next;
            }
        }
        return room == null ? null : new(room, room.Host == member.User, room.Controller == member.User);
    }

    private async Task Leave()
    {
        presence.Pointers.TryRemove(Context.ConnectionId, out _);
        if (!presence.Active.TryRemove(Context.ConnectionId, out var prior)) return;
        presence.Seen.TryRemove(Context.ConnectionId, out _);
        await db.Set<LiveMember>().Where(x => x.Instance == presence.Instance && x.Connection == Context.ConnectionId).ExecuteDeleteAsync();
        await updates.Publish(new(prior.Space, prior.Book, 0, "left"), CancellationToken.None);
    }
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await Leave();
        await base.OnDisconnectedAsync(exception);
    }
}

public sealed class LiveChanges(Presence presence, IHubContext<BookHub> hub, IServiceScopeFactory scopes, OurChapterDbContext db, TimeProvider clock) : IRealtime
{
    public Task Publish(Changed change, CancellationToken ct) => Send(change, ct);
    public Task<int> Joined(Subscription current, CancellationToken ct) =>
        Send(new(current.Space, current.Book, 0, "joined"), ct);

    private async Task<int> Send(Changed change, CancellationToken ct)
    {
        var people = await Count(change.SpaceId, change.Resource, ct);
        foreach (var (client, subscription) in presence.Active)
        {
            if (subscription.Book != change.Resource || subscription.Space != change.SpaceId) continue;
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            if (await sp.GetRequiredService<Access>().Bind(subscription.User, subscription.Session, ct)
                && sp.GetRequiredService<Actor>().Tenant == subscription.Space
                && await Application.Publishing.Publishing.Available(sp.GetRequiredService<OurChapterDbContext>(), subscription.Space,
                    subscription.Memory ? "memory" : "book", change.Resource, ct))
            {
                if (!presence.Active.TryGetValue(client, out var current) || current != subscription) continue;
                if (!presence.Seen.TryGetValue(client, out var prior)) continue;
                if (change.Kind is "joined" or "left" && prior.People == people) continue;
                if (change.Kind is not ("comment" or "reaction" or "shared-favorite") && change.Version > 0 && change.Version <= prior.Version) continue;
                if (!presence.Seen.TryUpdate(client, (Math.Max(prior.Version, change.Version), people), prior)) continue;
                await hub.Clients.Client(client).SendAsync("changed", change.Resource, change.Version, change.Kind, ct);
            }
            else presence.Active.TryRemove(new KeyValuePair<string, Subscription>(client, subscription));
        }
        return people;
    }
    internal Task<int> Count(Guid space, Guid target, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return db.Set<LiveMember>().Where(x => x.SpaceId == space && x.Target == target && x.Expires > now &&
            db.Sessions.Any(s => s.Id == x.Session && !s.Revoked && s.UserId == x.UserId && s.Until > now) &&
            db.Users.Any(u => u.Id == x.UserId && !u.ErasureRequested && !u.Suspended && u.EmailConfirmed) &&
            db.Members.Any(m => m.UserId == x.UserId && m.SpaceId == space) && db.Spaces.Any(s => s.Id == space && !s.Restricted))
            .Select(x => x.UserId).Distinct().CountAsync(ct);
    }

    internal async Task Poll(string client, Subscription s, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var lease = db.Set<LiveMember>().Where(x => x.Instance == presence.Instance && x.Connection == client && x.Target == s.Book);
        using var scope = scopes.CreateScope();
        var sp = scope.ServiceProvider;
        if (!await sp.GetRequiredService<Access>().Bind(s.User, s.Session, ct) || sp.GetRequiredService<Actor>().Tenant != s.Space ||
            !await Application.Publishing.Publishing.Available(sp.GetRequiredService<OurChapterDbContext>(), s.Space,
                s.Memory ? "memory" : "book", s.Book, ct))
        {
            presence.Active.TryRemove(new KeyValuePair<string, Subscription>(client, s));
            await lease.ExecuteDeleteAsync(ct);
            return;
        }
        await lease.Where(x => x.Expires < now.AddSeconds(15)).ExecuteUpdateAsync(u => u.SetProperty(x => x.Expires, now.AddSeconds(30)), ct);
        if (!presence.Seen.TryGetValue(client, out var seen) || !presence.Active.TryGetValue(client, out var active) || active != s) return;
        var count = await Count(s.Space, s.Book, ct);
        if (seen.People != 0 && count != seen.People)
            await Send(new(s.Space, s.Book, 0, count > seen.People ? "joined" : "left"), ct);
        // Every replica reads the committed audit and revision streams with its own connection cursor.
        if (s.Memory)
        {
            var changes = await db.Audits.Where(a => a.SpaceId == s.Space && a.ResourceType == "memory" && a.Target == s.Book &&
                a.ResourceVersion > seen.Version).OrderBy(a => a.ResourceVersion).Take(50).Select(a => a.ResourceVersion).ToListAsync(ct);
            foreach (var version in changes) await Send(new(s.Space, s.Book, version!.Value, "updated"), ct);
        }
        else
        {
            var changes = await sp.GetRequiredService<OurChapterDbContext>().Revisions.Where(r => r.SpaceId == s.Space &&
                r.BookId == s.Book && r.Number > seen.Version).OrderBy(r => r.Number).Take(50).Select(r => new { r.Number, r.Action }).ToListAsync(ct);
            foreach (var change in changes) await Send(new(s.Space, s.Book, change.Number, change.Action), ct);
        }
    }
}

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

public sealed record Subscription(Guid User, Guid Session, Guid Space, Guid Book, bool Memory = false, string? Name = null);
public sealed record MediaSync(Guid SessionId, bool HostOptIn, bool GuestOptIn, int Sequence, Guid? Page, Guid? Element,
    string State, double Position, Guid? UpdatedBy, DateTimeOffset At);
public sealed record MediaSyncView(Guid Session, bool OptedIn, bool PartnerOptedIn, bool Active, int Sequence,
    Guid? Page, Guid? Element, string State, double Position, Guid? UpdatedBy, DateTimeOffset At);

public sealed class Presence
{
    internal ConcurrentDictionary<(Guid Space, Guid Book), Reading> Rooms { get; } = new();
    internal ConcurrentDictionary<(Guid Space, Guid Book), MediaSync> Media { get; } = new();
    internal ConcurrentDictionary<string, Pointer> Pointers { get; } = new();
    public Guid Instance { get; } = Guid.NewGuid();
    public ConcurrentDictionary<string, (int Version, int People)> Seen { get; } = new();
    public ConcurrentDictionary<string, Subscription> Active { get; } = new();
}

public sealed record Pointer(Guid Page, Guid? Element, double X, double Y, DateTimeOffset At, string? Author = null);
public sealed record ReadingView(Reading Room, bool Host, bool Controls);

public sealed class BookHub(Access access, Actor actor, OurChapterDbContext db, Presence presence, LiveChanges updates, IBookPageReader pageReader, TimeProvider clock) : Hub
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
        var displayName = await db.Users.AsNoTracking().Where(u => u.Id == user && !u.ErasureRequested)
            .Select(u => u.DisplayName).SingleOrDefaultAsync(Context.ConnectionAborted);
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
        var current = new Subscription(user, session, actor.Space, book, memory, string.IsNullOrWhiteSpace(displayName) ? null : displayName);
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
        {
            var next = new Pointer(page, element, x, y, now, member.Name);
            presence.Pointers[Context.ConnectionId] = next;
            await updates.PushPointer(member, next, Context.ConnectionAborted);
        }
        return presence.Pointers.Where(p => p.Value.At.AddSeconds(5) > now && presence.Active.TryGetValue(p.Key, out var other)
            && other.Space == member.Space && other.Book == member.Book && !other.Memory && other.User != member.User)
            .OrderByDescending(p => p.Value.At).Select(p => p.Value).FirstOrDefault();
    }

    private async Task<Reading?> ResolveRoom(Subscription member, DateTimeOffset now, CancellationToken ct)
    {
        var key = (member.Space, member.Book);
        foreach (var stale in presence.Rooms.Where(p => p.Value.Until <= now))
        {
            presence.Rooms.TryRemove(stale);
            presence.Media.TryRemove(stale.Key, out _);
        }
        if (presence.Rooms.TryGetValue(key, out var room))
        {
            if (room.Until > now) return room;
            presence.Rooms.TryRemove(new KeyValuePair<(Guid, Guid), Reading>(key, room));
            presence.Media.TryRemove(key, out _);
        }
        var stored = await db.ReadingRooms.AsNoTracking()
            .SingleOrDefaultAsync(r => r.SpaceId == member.Space && r.BookId == member.Book, ct);
        if (stored == null) return null;
        if (stored.Until <= now)
        {
            await db.ReadingRooms.Where(r => r.SpaceId == member.Space && r.BookId == member.Book && r.Until <= now).ExecuteDeleteAsync(ct);
            return null;
        }
        // Revalidate current membership, authorization and edition page anchor on process restart recovery.
        var membersValid = await db.Members.AsNoTracking()
            .CountAsync(m => m.SpaceId == member.Space && (m.UserId == stored.HostUserId || m.UserId == stored.GuestUserId), ct) == 2;
        if (!membersValid || await pageReader.Find(member.Book, stored.PageId, stored.Revision, ct) == null)
        {
            await db.ReadingRooms.Where(r => r.SpaceId == member.Space && r.BookId == member.Book).ExecuteDeleteAsync(ct);
            return null;
        }
        var recovered = stored.ToReading();
        presence.Rooms[key] = recovered;
        return recovered;
    }

    public async Task<ReadingView?> ReadTogether(string action, Guid? session, int revision, Guid? page, int sequence)
    {
        var member = await AuthorizedBook();
        var key = (member.Space, member.Book);
        var ct = Context.ConnectionAborted;
        var now = clock.GetUtcNow();
        var room = await ResolveRoom(member, now, ct);
        if (room != null && (room.Host != member.User && room.Guest != member.User || room.Until <= now))
            throw new HubException("denied");
        if (action != "state")
        {
            if (action is "turn" or "invite")
            {
                var number = room?.Revision ?? revision;
                if (number < 1 || page == null || await pageReader.Find(member.Book, page.Value, number, ct) == null)
                    throw new HubException("denied");
            }
            if (action == "invite" && room == null && page.HasValue)
            {
                var guest = await db.Members.Where(m => m.SpaceId == member.Space && m.UserId != member.User)
                    .Select(m => (Guid?)m.UserId).SingleOrDefaultAsync(ct);
                if (!guest.HasValue) throw new HubException("denied");
                room = new(Guid.NewGuid(), member.User, guest.Value, revision, page.Value, now.AddMinutes(5), member.User);
                if (!presence.Rooms.TryAdd(key, room)) throw new HubException("conflict");
                presence.Media.TryRemove(key, out _);
                var persisted = await db.ReadingRooms.SingleOrDefaultAsync(r => r.SpaceId == member.Space && r.BookId == member.Book, ct);
                if (persisted != null)
                {
                    if (persisted.Until > now)
                    {
                        presence.Rooms.TryRemove(new KeyValuePair<(Guid, Guid), Reading>(key, room));
                        throw new HubException("conflict");
                    }
                    persisted.Apply(room);
                }
                else
                {
                    var row = new ReadingRoom { SpaceId = member.Space, BookId = member.Book };
                    row.Apply(room);
                    db.ReadingRooms.Add(row);
                }
                db.Notices.Add(new Notice { UserId = guest.Value, SpaceId = member.Space, Resource = member.Book,
                    Kind = "reading", Source = room.Id, At = now });
                try { await db.SaveChangesAsync(ct); }
                catch
                {
                    presence.Rooms.TryRemove(new KeyValuePair<(Guid, Guid), Reading>(key, room));
                    throw;
                }
                await updates.PushReading(member.Space, member.Book, room, ct);
            }
            else
            {
                if (room == null || room.Id != session) throw new HubException("conflict");
                var next = room.Apply(member.User, action, page, sequence, now);
                if (next == null)
                {
                    if (!presence.Rooms.TryRemove(new KeyValuePair<(Guid, Guid), Reading>(key, room))) throw new HubException("conflict");
                    presence.Media.TryRemove(key, out _);
                    await db.ReadingRooms.Where(r => r.SpaceId == member.Space && r.BookId == member.Book && r.SessionId == room.Id).ExecuteDeleteAsync(ct);
                    await updates.PushReading(member.Space, member.Book, null, ct);
                    await updates.PushReadingMedia(member.Space, member.Book, null, null, ct);
                }
                else
                {
                    var persisted = await db.ReadingRooms.SingleOrDefaultAsync(r => r.SpaceId == member.Space && r.BookId == member.Book && r.SessionId == room.Id, ct);
                    if (persisted == null || persisted.Sequence != sequence)
                    {
                        presence.Rooms.TryRemove(new KeyValuePair<(Guid, Guid), Reading>(key, room));
                        throw new HubException("conflict");
                    }
                    persisted.Apply(next);
                    try { await db.SaveChangesAsync(ct); }
                    catch (DbUpdateConcurrencyException)
                    {
                        presence.Rooms.TryRemove(new KeyValuePair<(Guid, Guid), Reading>(key, room));
                        throw new HubException("conflict");
                    }
                    if (!presence.Rooms.TryUpdate(key, next, room))
                        presence.Rooms[key] = next;
                    await updates.PushReading(member.Space, member.Book, next, ct);
                }
                room = next;
            }
        }
        return room == null ? null : new(room, room.Host == member.User, room.Controller == member.User);
    }

    private static MediaSyncView ProjectMedia(Reading room, MediaSync sync, Guid user)
    {
        var isHost = room.Host == user;
        var optedIn = isHost ? sync.HostOptIn : sync.GuestOptIn;
        var partnerOptedIn = isHost ? sync.GuestOptIn : sync.HostOptIn;
        return new(sync.SessionId, optedIn, partnerOptedIn, sync.HostOptIn && sync.GuestOptIn,
            sync.Sequence, sync.Page, sync.Element, sync.State, sync.Position, sync.UpdatedBy, sync.At);
    }

    public async Task<MediaSyncView?> ReadMedia(string action, Guid session, int sequence, Guid? page = null, Guid? element = null, double? position = null)
    {
        var member = await AuthorizedBook();
        var key = (member.Space, member.Book);
        var ct = Context.ConnectionAborted;
        var now = clock.GetUtcNow();
        var room = await ResolveRoom(member, now, ct);
        if (room == null || !room.Joined || room.Id != session || room.Until <= now ||
            room.Host != member.User && room.Guest != member.User)
            throw new HubException("denied");

        var current = presence.Media.GetOrAdd(key, _ => new MediaSync(room.Id, false, false, 0, null, null, "paused", 0, null, now));
        if (current.SessionId != room.Id)
        {
            current = new MediaSync(room.Id, false, false, 0, null, null, "paused", 0, null, now);
            presence.Media[key] = current;
        }
        if (action == "state") return ProjectMedia(room, current, member.User);

        var isHost = room.Host == member.User;
        MediaSync next;
        if (action is "optin" or "optout")
        {
            var enable = action == "optin";
            next = isHost
                ? current with { HostOptIn = enable, Sequence = current.Sequence + 1, State = enable ? current.State : "paused", UpdatedBy = member.User, At = now }
                : current with { GuestOptIn = enable, Sequence = current.Sequence + 1, State = enable ? current.State : "paused", UpdatedBy = member.User, At = now };
        }
        else if (action is "play" or "pause" or "seek")
        {
            if (!current.HostOptIn || !current.GuestOptIn) throw new HubException("denied");
            if (sequence != current.Sequence) throw new HubException("conflict");
            if (!page.HasValue || !element.HasValue) throw new HubException("denied");
            var pos = position ?? current.Position;
            if (double.IsNaN(pos) || double.IsInfinity(pos) || pos < 0 || pos > 86400) throw new HubException("denied");
            var canvas = await pageReader.Find(member.Book, page.Value, room.Revision, ct);
            if (canvas == null) throw new HubException("denied");
            var eligible = (element.Value == canvas.Id && canvas.Audio.HasValue) ||
                canvas.Elements.Any(e => e.Id == element.Value && e.Kind is "audio" or "video" && e.Style?.Hidden != true && e.Media.HasValue);
            if (!eligible) throw new HubException("denied");
            var nextState = action == "play" ? "playing" : action == "pause" ? "paused" : current.State;
            next = current with { Sequence = current.Sequence + 1, Page = page, Element = element, State = nextState, Position = pos, UpdatedBy = member.User, At = now };
        }
        else throw new HubException("denied");

        if (!presence.Media.TryUpdate(key, next, current)) throw new HubException("conflict");
        await updates.PushReadingMedia(member.Space, member.Book, room, next, ct);
        return ProjectMedia(room, next, member.User);
    }

    private async Task Leave()
    {
        presence.Pointers.TryRemove(Context.ConnectionId, out _);
        if (!presence.Active.TryRemove(Context.ConnectionId, out var prior)) return;
        presence.Seen.TryRemove(Context.ConnectionId, out _);
        await db.Set<LiveMember>().Where(x => x.Instance == presence.Instance && x.Connection == Context.ConnectionId).ExecuteDeleteAsync();
        var hasSiblingConnection = presence.Active.Values.Any(s => s.Space == prior.Space && s.Book == prior.Book && s.User == prior.User && s.Memory == prior.Memory);
        if (!prior.Memory && !hasSiblingConnection)
        {
            var key = (prior.Space, prior.Book);
            if (presence.Rooms.TryGetValue(key, out var room) && presence.Media.TryGetValue(key, out var media) && media.SessionId == room.Id)
            {
                var updated = room.Host == prior.User
                    ? media with { HostOptIn = false, State = "paused", Sequence = media.Sequence + 1, At = clock.GetUtcNow() }
                    : room.Guest == prior.User
                        ? media with { GuestOptIn = false, State = "paused", Sequence = media.Sequence + 1, At = clock.GetUtcNow() }
                        : media;
                if (updated != media && presence.Media.TryUpdate(key, updated, media))
                    await updates.PushReadingMedia(prior.Space, prior.Book, room, updated, CancellationToken.None);
            }
        }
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

    internal async Task PushPointer(Subscription sender, Pointer pointer, CancellationToken ct)
    {
        foreach (var (client, subscription) in presence.Active)
        {
            if (subscription.Memory || subscription.Book != sender.Book || subscription.Space != sender.Space || subscription.User == sender.User) continue;
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            if (await sp.GetRequiredService<Access>().Bind(subscription.User, subscription.Session, ct)
                && sp.GetRequiredService<Actor>().Tenant == sender.Space
                && await Application.Publishing.Publishing.Available(sp.GetRequiredService<OurChapterDbContext>(), sender.Space, "book", sender.Book, ct))
                await hub.Clients.Client(client).SendAsync("pointer", sender.Book, pointer, ct);
            else presence.Active.TryRemove(new KeyValuePair<string, Subscription>(client, subscription));
        }
    }

    internal async Task PushReading(Guid space, Guid book, Reading? room, CancellationToken ct)
    {
        foreach (var (client, subscription) in presence.Active)
        {
            if (subscription.Memory || subscription.Book != book || subscription.Space != space) continue;
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            if (await sp.GetRequiredService<Access>().Bind(subscription.User, subscription.Session, ct)
                && sp.GetRequiredService<Actor>().Tenant == space
                && await Application.Publishing.Publishing.Available(sp.GetRequiredService<OurChapterDbContext>(), space, "book", book, ct))
            {
                var view = room == null ? null : new ReadingView(room, room.Host == subscription.User, room.Controller == subscription.User);
                await hub.Clients.Client(client).SendAsync("reading", book, view, ct);
            }
            else presence.Active.TryRemove(new KeyValuePair<string, Subscription>(client, subscription));
        }
    }

    internal async Task PushReadingMedia(Guid space, Guid book, Reading? room, MediaSync? sync, CancellationToken ct)
    {
        foreach (var (client, subscription) in presence.Active)
        {
            if (subscription.Memory || subscription.Book != book || subscription.Space != space) continue;
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            if (await sp.GetRequiredService<Access>().Bind(subscription.User, subscription.Session, ct)
                && sp.GetRequiredService<Actor>().Tenant == space
                && await Application.Publishing.Publishing.Available(sp.GetRequiredService<OurChapterDbContext>(), space, "book", book, ct))
            {
                MediaSyncView? view = null;
                if (room != null && sync != null)
                {
                    var isHost = room.Host == subscription.User;
                    var optedIn = isHost ? sync.HostOptIn : sync.GuestOptIn;
                    var partnerOptedIn = isHost ? sync.GuestOptIn : sync.HostOptIn;
                    view = new(sync.SessionId, optedIn, partnerOptedIn, sync.HostOptIn && sync.GuestOptIn,
                        sync.Sequence, sync.Page, sync.Element, sync.State, sync.Position, sync.UpdatedBy, sync.At);
                }
                await hub.Clients.Client(client).SendAsync("readingMedia", book, view, ct);
            }
            else presence.Active.TryRemove(new KeyValuePair<string, Subscription>(client, subscription));
        }
    }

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

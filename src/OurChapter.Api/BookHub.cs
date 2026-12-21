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
    public ConcurrentDictionary<string, Subscription> Active { get; } = new();
}

public sealed class BookHub(Access access, Actor actor, OurChapterDbContext db, Presence presence, LiveChanges updates) : Hub
{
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
    public Task Subscribe(Guid book) => Join(book, false);
    public Task SubscribeMemory(Guid memory) => Join(memory, true);
    private async Task Join(Guid book, bool memory)
    {
        var user = Guid.Parse(Context.User!.FindFirstValue("sub")!);
        var session = Guid.Parse(Context.User!.FindFirstValue("sid")!);
        if (!await access.Bind(user, session, Context.ConnectionAborted) || actor.Tenant == null ||
           !await Application.Publishing.Publishing.Available(db, actor.Space, memory ? "memory" : "book", book, Context.ConnectionAborted))
            throw new HubException("denied");
        presence.Active[Context.ConnectionId] = new(user, session, actor.Space, book, memory);
        await updates.Publish(new(actor.Space, book, 0, "joined"), Context.ConnectionAborted);
    }
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (presence.Active.TryRemove(Context.ConnectionId, out var prior))
            await updates.Publish(new(prior.Space, prior.Book, 0, "left"), CancellationToken.None);
        await base.OnDisconnectedAsync(exception);
    }
}

public sealed class LiveChanges(Presence presence, IHubContext<BookHub> hub, IServiceScopeFactory scopes) : IRealtime
{
    public async Task Publish(Changed change, CancellationToken ct)
    {
        foreach (var (client, subscription) in presence.Active)
        {
            if (subscription.Book != change.Resource || subscription.Space != change.SpaceId) continue;
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            if (await sp.GetRequiredService<Access>().Bind(subscription.User, subscription.Session, ct)
                && sp.GetRequiredService<Actor>().Tenant == subscription.Space
                && await Application.Publishing.Publishing.Available(sp.GetRequiredService<OurChapterDbContext>(), subscription.Space,
                    subscription.Memory ? "memory" : "book", change.Resource, ct))
                await hub.Clients.Client(client).SendAsync("changed", change.Resource, change.Version, change.Kind, ct);
            else presence.Active.TryRemove(client, out _);
        }
    }
}

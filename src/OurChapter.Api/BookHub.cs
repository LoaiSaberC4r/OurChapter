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

public sealed record Subscription(Guid User, Guid Session, Guid Space, Guid Book);
public sealed class Presence
{
    public ConcurrentDictionary<string, Subscription> Active { get; } = new();
}

public sealed class BookHub(Access access, Actor actor, OurChapterDbContext db, Presence presence, LiveChanges updates) : Hub
{
    public async Task Subscribe(Guid book)
    {
        var user = Guid.Parse(Context.User!.FindFirstValue("sub")!);
        var session = Guid.Parse(Context.User!.FindFirstValue("sid")!);
        if (!await access.Bind(user, session, Context.ConnectionAborted) || actor.Tenant == null ||
           !await db.Books.AnyAsync(x => x.Id == book && x.SpaceId == actor.Space && x.Deleted == null, Context.ConnectionAborted))
            throw new HubException("denied");
        presence.Active[Context.ConnectionId] = new(user, session, actor.Space, book);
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
                && await sp.GetRequiredService<OurChapterDbContext>().Books.AnyAsync(x => x.Id == change.Resource && x.Deleted == null, ct))
                await hub.Clients.Client(client).SendAsync("changed", change.Resource, change.Version, change.Kind, ct);
        }
    }
}

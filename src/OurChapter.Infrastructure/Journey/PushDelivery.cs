using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.AspNetCore.DataProtection;
using OurChapter.Application.Journey;
using System.Net;
using System.Text.Json;

namespace OurChapter.Infrastructure.Journey;

public sealed class PushTransport(HttpClient client, IConfiguration config)
{
    public async Task<bool> Deliver(Subscribe input, string message, CancellationToken ct)
    {
        var allowed = config.GetSection("Push:AllowedHosts").Get<string[]>() ?? [];
        Require(Uri.TryCreate(input.Endpoint, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsDefaultPort &&
            uri.UserInfo == "" && uri.Fragment == "" && allowed.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase), "push.endpoint");
        var device = new PushSubscription { Endpoint = input.Endpoint };
        device.SetKey(PushEncryptionKeyName.Auth, input.Auth);
        device.SetKey(PushEncryptionKeyName.P256DH, input.P256dh);
        var auth = new VapidAuthentication(Found(config["Push:PublicKey"]), Found(config["Push:PrivateKey"])) { Subject = Found(config["Push:Subject"]) };
        var sender = new PushServiceClient(client) { AutoRetryAfter = false };
        try
        {
            await sender.RequestPushMessageDeliveryAsync(device, new PushMessage(JsonSerializer.Serialize(new { title = "OurChapter", body = message }))
                { TimeToLive = 3600 }, auth, VapidAuthenticationScheme.Vapid, ct);
            return true;
        }
        catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) { return false; }
    }
}

internal sealed class PushDelivery(OurChapterDbContext db, IDataProtectionProvider protection, PushTransport transport, TimeProvider clock) : IJobHandler
{
    public string Kind => "push";
    public async Task Run(Job job, CancellationToken ct)
    {
        var attempt = await db.Set<PushAttempt>().SingleOrDefaultAsync(x => x.Id == job.Target && x.UserId == job.UserId, ct);
        if (attempt == null) return;
        // Save with the job completion, including terminal opt-outs. A thrown transport error rolls this back.
        db.Remove(attempt);
        var notice = await db.Notices.SingleOrDefaultAsync(n => n.Id == attempt.Notice && n.UserId == job.UserId && !n.Read, ct);
        var subscription = await db.Set<Subscription>().SingleOrDefaultAsync(x => x.UserId == job.UserId && x.Id == attempt.Device, ct);
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == job.UserId && !x.Suspended && !x.ErasureRequested, ct);
        if (notice == null || user == null || subscription == null || !user.Wants(notice.Kind)) return;
        if (notice.SpaceId != Guid.Empty && !await db.Members.AnyAsync(m => m.SpaceId == notice.SpaceId && m.UserId == user.Id &&
            db.Spaces.Any(s => s.Id == m.SpaceId && !s.Restricted), ct)) return;
        var data = protection.CreateProtector("OurChapter.Push", user.Id.ToString(), subscription.Key).Unprotect(subscription.ProtectedData);
        // Legacy or ambiguous subscriptions are silent until an authenticated browser reconciles.
        var bound = JsonSerializer.Deserialize<BoundDevice>(data);
        if (bound?.Device == null || await db.Set<Subscription>().AnyAsync(x => x.Key == subscription.Key && x.UserId != user.Id, ct)) return;
        var now = clock.GetUtcNow();
        if (!await db.Sessions.AnyAsync(s => s.Id == bound.Session && s.UserId == user.Id && !s.Revoked && s.Until > now, ct)) return;
        var input = bound.Device;
        var message = user.Language == "ar" ? "لديك إشعار جديد" : "You have a new notification";
        if (!await transport.Deliver(input, message, ct))
            await db.Set<Subscription>().Where(x => x.Id == subscription.Id && x.ProtectedData == subscription.ProtectedData).ExecuteDeleteAsync(ct);
    }
}
public sealed class PushAttempt : Entity
{
    public Guid UserId { get; init; }
    public Guid Device { get; init; }
    public Guid Notice { get; init; }
}

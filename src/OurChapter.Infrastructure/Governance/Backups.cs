using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Media;

namespace OurChapter.Infrastructure.Governance;

internal sealed class Backups(OurChapterDbContext db, Actor actor, Access access, IAtomic atomic, TimeProvider clock,
    IConfiguration config, IPrivateVolume files) : IBackups, IJobHandler
{
    public string Kind => "backup";
    private bool IsProviderManaged => string.Equals(config["Backup:Mode"], "ProviderManaged", StringComparison.OrdinalIgnoreCase);
    private string Root => Path.GetFullPath(config["Backup:Root"] ?? throw new Rule("backup.configuration", 503));
    private string Exchange => Path.GetFullPath(config["Backup:Exchange"] ?? throw new Rule("backup.configuration", 503));
    private string Keys => Path.GetFullPath(config["Backup:Keys"] ?? throw new Rule("backup.configuration", 503));
    private void Check()
    {
        Require(!IsProviderManaged, "backup.provider_managed", 503);
        var paths = new[] { Root, Exchange, Keys, files.Root }.Select(p => Path.TrimEndingDirectorySeparator(p) + Path.DirectorySeparatorChar).ToArray();
        Require(paths.All(p => paths.Count(q => p.StartsWith(q, StringComparison.OrdinalIgnoreCase)) == 1), "backup.configuration", 503);
    }
    public Task<Receipt> Start(Guid operation, CancellationToken ct) => atomic.Run(async () =>
    {
        Check();
        Require(operation != Guid.Empty);
        var existing = await db.Jobs.SingleOrDefaultAsync(j => j.Kind == Kind && j.OperationId == operation, ct);
        if (existing != null)
        {
            Require(existing.UserId == actor.User, "conflict", 409);
            return new Receipt(existing.Target);
        }
        var id = Guid.NewGuid();
        db.Jobs.Add(new Job
        {
            Kind = Kind,
            UserId = actor.User,
            SessionId = actor.Session,
            Target = id,
            OperationId = operation,
            Due = clock.GetUtcNow()
        });
        return new Receipt(id);
    }, ct);
    public Task<Receipt> Verify(Guid id, DateTimeOffset? until, CancellationToken ct) => atomic.Run(async () =>
    {
        Require(!IsProviderManaged, "backup.provider_managed", 503);
        var source = Found(await db.Jobs.SingleOrDefaultAsync(j => j.Kind == "backup" && j.Target == id && j.Done && !j.Cancelled && j.Retired == null, ct));
        Require(until == null || until > source.Completed && until < clock.GetUtcNow(), "backup.point");
        var prior = await db.Jobs.Where(j => j.Kind == "restore-check" && j.OperationId == id && j.RestoreAt == until)
            .OrderByDescending(j => j.Created).FirstOrDefaultAsync(ct);
        if (prior != null && !prior.Failed && !prior.Cancelled) return new Receipt(prior.Id);
        var job = new Job { Kind = "restore-check", OperationId = id, Target = Guid.NewGuid(), RestoreAt = until?.ToUniversalTime(), UserId = actor.User, SessionId = actor.Session, Due = clock.GetUtcNow() };
        db.Jobs.Add(job);
        return new Receipt(job.Id);
    }, ct);
    public async Task<List<BackupStatus>> List(Guid? id, int offset, CancellationToken ct)
    {
        var jobs = await db.Jobs.AsNoTracking().Where(j => j.Kind == "backup" && (id == null || j.Target == id))
            .OrderByDescending(j => j.Created).ThenBy(j => j.Id).Skip(Math.Max(0, offset)).Take(50).ToListAsync(ct);
        var ids = jobs.Select(j => j.Target).ToArray();
        var checks = await db.Jobs.AsNoTracking().Where(j => j.Kind == "restore-check" && j.OperationId != null && ids.Contains(j.OperationId.Value))
            .GroupBy(j => j.OperationId!.Value).Select(g => g.OrderByDescending(j => j.Created).ThenByDescending(j => j.Id).First()).ToDictionaryAsync(j => j.OperationId!.Value, ct);
        return jobs.Select(j =>
        {
            var verify = checks.GetValueOrDefault(j.Target);
            return new BackupStatus(j.Target, j.Retired == null ? j.State : "retired", j.Created, j.Completed, j.Failure, verify?.State,
                verify?.Done == true && !verify.Cancelled ? verify.Completed : null, verify?.RestoreAt, j.Retired, verify?.Failure);
        }).ToList();
    }

    public async Task Schedule(CancellationToken ct)
    {
        if (IsProviderManaged) return;
        if (config["Backup:Root"] != null)
        {
            await Retire(ct);
            await RecoverWorkspace(ct);
        }
        var hours = config.GetValue("Backup:EveryHours", 0);
        if (hours == 0) return;
        Require(hours is >= 1 and <= 720, "backup.configuration", 503);
        Check();
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        if (!await db.Jobs.AnyAsync(x => x.Kind == "backup" && (x.Created > now.AddHours(-hours) || !x.Done && !x.Failed), ct))
        {
            db.Jobs.Add(new Job { Kind = Kind, Target = Guid.NewGuid(), UserId = Guid.Empty, Due = now });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }
    private SqlRecovery Recovery(string dir) => new(db.Database.GetConnectionString()!, dir,
        config["Backup:SqlExchange"] is string bridge ? bridge.TrimEnd('/', '\\') + "/" + Path.GetFileName(dir) : dir);

    private async Task RecoverWorkspace(CancellationToken ct)
    {
        if (!Directory.Exists(Exchange)) return;
        var cutoff = clock.GetUtcNow().AddHours(-1).UtcDateTime;
        foreach (var dir in new DirectoryInfo(Exchange).EnumerateDirectories().Where(d => d.LastWriteTimeUtc < cutoff).Take(20))
        {
            if (!Guid.TryParseExact(dir.Name, "N", out var lease) || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var marker = Path.Combine(dir.FullName, "owner");
            if (!File.Exists(marker) || !Guid.TryParseExact(await File.ReadAllTextAsync(marker, ct), "N", out var job)) continue;
            if (!await db.Jobs.AnyAsync(j => j.Id == job && (j.Kind == "backup" || j.Kind == "restore-check") &&
                (j.Lease == null || j.Lease != lease), ct)) continue;
            await Recovery(dir.FullName).DropScratch(ct);
            dir.Delete(true);
        }
    }

    private async Task Retire(CancellationToken ct)
    {
        Check();
        var days = config.GetValue("Backup:RetentionDays", 30);
        Require(days is >= 1 and <= 365, "backup.configuration", 503);
        var now = clock.GetUtcNow();
        var cutoff = now.AddDays(-days);
        // Commit a tombstone before touching disk. A crash leaves a retryable disposal job.
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var expired = await db.Jobs.Where(j => j.Kind == "backup" && j.Retired == null && j.Completed < cutoff &&
            (j.Done || j.Failed) && !db.Jobs.Any(v => v.OperationId == j.Target && v.Kind == "restore-check" && !v.Failed && !v.Done))
            .OrderBy(j => j.Completed).Take(10).ToListAsync(ct);
        foreach (var item in expired)
        {
            item.Retired = now;
            db.Jobs.Add(new Job { Kind = "retire-backup", Target = item.Target, UserId = Guid.Empty, Due = now });
            db.Audits.Add(new Audit { UserId = Guid.Empty, Target = item.Target, Action = "admin.backup.retired", At = now });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
    public async Task DisposeSet(Guid id, CancellationToken ct)
    {
        Check();
        Require(await db.Jobs.AnyAsync(j => j.Kind == Kind && j.Target == id && j.Retired != null, ct), "backup.retention");
        var dir = new DirectoryInfo(Path.Combine(Root, id.ToString("N")));
        if (!dir.Exists) return;
        Require(!dir.Attributes.HasFlag(FileAttributes.ReparsePoint) && !dir.EnumerateDirectories().Any(), "backup.inventory");
        foreach (var file in dir.EnumerateFiles())
        {
            ct.ThrowIfCancellationRequested();
            file.Delete();
        }
        dir.Delete();
    }
    private async Task Authorize(Job job, CancellationToken ct)
    {
        if (job.UserId == Guid.Empty)
            Require(job.Kind == Kind && config.GetValue("Backup:EveryHours", 0) > 0, "denied", 403);
        else Require(job.SessionId.HasValue && await access.Bind(job.UserId, job.SessionId.Value, ct) &&
            await db.UserClaims.AnyAsync(x => x.UserId == job.UserId && x.ClaimType == "permission" && x.ClaimValue == "backup.manage", ct), "denied", 403);
        Require(await db.Jobs.AnyAsync(j => j.Id == job.Id && j.Lease == job.Lease && j.Due > clock.GetUtcNow() &&
            !j.CancelRequested && !j.Done, ct), "conflict", 409);
    }
    public async Task Run(Job job, CancellationToken ct)
    {
        Check();
        await Authorize(job, ct);
        var verify = job.Kind == "restore-check";
        var id = verify ? job.OperationId!.Value : job.Target;
        Require(await db.Jobs.AnyAsync(j => j.Kind == Kind && j.Target == id && j.Retired == null, ct), "backup.retired");
        var set = Path.Combine(Root, id.ToString("N"));
        Directory.CreateDirectory(Exchange);
        Directory.CreateDirectory(Keys);
        Directory.CreateDirectory(Root);
        var protector = DataProtectionProvider.Create(new DirectoryInfo(Keys), builder =>
        {
            if (config["Backup:CertificatePath"] is { Length: > 0 } certPath)
            {
                var cert = X509CertificateLoader.LoadPkcs12FromFile(
                    certPath,
                    config["Backup:CertificatePassword"] ?? throw new Rule("backup.configuration", 503),
                    X509KeyStorageFlags.EphemeralKeySet);
                builder.ProtectKeysWithCertificate(cert);
            }
            else if (config["Backup:CertificateThumbprint"] is { Length: > 0 } certificate)
                builder.ProtectKeysWithCertificate(certificate);
        }).CreateProtector("OurChapter.Backup.v1", id.ToString("N"));
        var working = Directory.CreateDirectory(Path.Combine(Exchange, job.Lease!.Value.ToString("N"))).FullName;
        var archive = new ProtectedSet(protector, set, working);
        var sql = Recovery(working);
        await File.WriteAllTextAsync(Path.Combine(working, "owner"), job.Id.ToString("N"), ct);
        try
        {
            if (!verify && !Directory.Exists(set))
            {
                await sql.Backup(ct);
                await sql.Isolated(async copy =>
                {
                    var objects = await Inventory(copy, ct);
                    await archive.Write(objects, files, ct);
                }, ct);
                await Authorize(job, ct);
                Directory.Move(Path.Combine(working, "sealed"), set);
            }
            else
            {
                var manifest = await archive.Restore(ct);
                Guid? marker = null;
                if (job.RestoreAt is { } point)
                {
                    // On an idle database, time passing alone does not advance the last logged commit.
                    // Persist a post-boundary audit and check it is absent from the recovered copy.
                    var serverNow = await db.Database.SqlQueryRaw<DateTimeOffset>("SELECT SYSDATETIMEOFFSET() AS Value").SingleAsync(ct);
                    var delay = point.AddSeconds(2) - serverNow;
                    Require(delay < TimeSpan.FromSeconds(10), "backup.time");
                    if (delay > TimeSpan.Zero) await Task.Delay(delay, clock, ct);
                    await Authorize(job, ct);
                    var audit = new Audit { UserId = job.UserId, Target = id, Action = "admin.restore.requested", At = clock.GetUtcNow() };
                    db.Audits.Add(audit);
                    await db.SaveChangesAsync(ct);
                    marker = audit.Id;
                }
                await sql.Isolated(async copy =>
                {
                    if (marker.HasValue) Require(!await copy.Audits.AnyAsync(a => a.Id == marker.Value, ct), "backup.time");
                    var expected = await Inventory(copy, ct);
                    Require(expected.SetEquals(manifest), "backup.inventory");
                    var sample = await copy.Assets.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking().Where(a =>
                        a.Scope == "shared" && a.State == "ready" && a.Deleted == null &&
                        copy.Spaces.Any(s => s.Id == a.SpaceId && !s.Restricted) &&
                        copy.Members.Any(m => m.SpaceId == a.SpaceId && m.UserId == a.UserId))
                        .Select(a => new { a.Id, a.Size, a.Digest }).FirstOrDefaultAsync(ct);
                    if (sample != null)
                    {
                        await using var file = File.OpenRead(Path.Combine(working, $"{sample.Id:N}.original"));
                        Require(file.Length == sample.Size && (sample.Digest == null ||
                            Convert.ToHexString(await SHA256.HashDataAsync(file, ct)) == sample.Digest), "backup.checksum");
                    }
                    var publication = await copy.Publications.Where(p => p.State == "ready" && p.Until > clock.GetUtcNow())
                        .Select(p => new { p.Id, p.Kind }).FirstOrDefaultAsync(ct);
                    if (publication != null)
                    {
                        var name = $"{publication.Id:N}." + (publication.Kind == "pdf" ? "pdf" : "zip");
                        await using var file = File.OpenRead(Path.Combine(working, name));
                        var header = new byte[4];
                        await file.ReadExactlyAsync(header, ct);
                        Require(publication.Kind == "pdf" ? header.AsSpan().SequenceEqual("%PDF"u8) : header.AsSpan().StartsWith("PK"u8), "backup.publication");
                    }
                    // A verification copy is never a serving database. Block all spaces,
                    // sessions, deliveries and queued jobs, including post-snapshot removals.
                    await copy.Spaces.ExecuteUpdateAsync(u => u.SetProperty(s => s.Restricted, true), ct);
                    await copy.Sessions.ExecuteUpdateAsync(u => u.SetProperty(s => s.Revoked, true), ct);
                    await copy.Jobs.ExecuteUpdateAsync(u => u.SetProperty(j => j.Done, true), ct);
                    await copy.EmailOutboxMessages.ExecuteDeleteAsync(ct);
                    await copy.Challenges.ExecuteUpdateAsync(u => u.SetProperty(c => c.Closed, true), ct);
                    Require(!await copy.Spaces.AnyAsync(s => !s.Restricted, ct) &&
                        !await copy.Sessions.AnyAsync(s => !s.Revoked, ct), "backup.restricted");
                    var book = await copy.Books.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking()
                        .Where(b => b.Deleted == null).FirstOrDefaultAsync(ct);
                    if (book != null)
                    {
                        var assembled = await Application.Books.Studio.LoadDesign(copy, book.SpaceId, book, ct);
                        _ = assembled.Snapshot();
                        var latestRev = await copy.Revisions.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking()
                            .Where(r => r.SpaceId == book.SpaceId && r.BookId == book.Id)
                            .OrderByDescending(r => r.Number).Select(r => new { r.Number, r.Snapshot })
                            .FirstOrDefaultAsync(ct);
                        if (latestRev != null)
                        {
                            var replayed = await Application.Books.RevisionHistory.Read(copy, book.SpaceId, book.Id, latestRev.Number, latestRev.Snapshot, ct);
                            _ = replayed.Snapshot();
                        }
                    }
                }, ct, job.RestoreAt);
            }
            await Authorize(job, ct);
            db.Audits.Add(new Audit { UserId = job.UserId, Target = id, Action = verify ? "admin.restore.verified" : "admin.backup", At = clock.GetUtcNow() });
        }
        finally
        {
            // Generated lease directory under the configured private SQL exchange.
            if (Path.GetDirectoryName(working) == Path.TrimEndingDirectorySeparator(Exchange) && Path.GetFileName(working) == job.Lease.Value.ToString("N"))
                Directory.Delete(working, true);
        }
    }
    private static async Task<HashSet<string>> Inventory(OurChapterDbContext copy, CancellationToken ct)
    {
        // The database was restored from the exact copy-only backup being packaged.
        var objects = new HashSet<string>();
        await foreach (var a in copy.Assets.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking().Where(a => a.State == "ready")
            .Select(a => new { a.Id, a.Kind, a.PreviewKey }).AsAsyncEnumerable().WithCancellation(ct))
        {
            objects.Add($"{a.Id:N}.original");
            if (a.Kind != "attachment") objects.Add($"{a.PreviewKey ?? a.Id:N}." + (a.Kind == "audio" ? "sample" : "thumb"));
            if (a.Kind is "video" or "audio") objects.Add($"{a.Id:N}.play");
        }
        await foreach (var p in copy.Publications.AsNoTracking().Where(p => p.State == "ready").AsAsyncEnumerable().WithCancellation(ct))
            objects.Add($"{p.Id:N}." + (p.Kind == "pdf" ? "pdf" : "zip"));
        await foreach (var a in copy.Artifacts.AsNoTracking().Where(a => a.Published).AsAsyncEnumerable().WithCancellation(ct))
            objects.Add($"{a.Target:N}.{a.Variant}");
        await foreach (var key in copy.Chunks.Select(x => x.Key).AsAsyncEnumerable().WithCancellation(ct)) objects.Add($"{key:N}.part");
        await foreach (var key in copy.Set<StagedPart>().Select(x => x.Id).AsAsyncEnumerable().WithCancellation(ct)) objects.Add($"{key:N}.part");
        return objects;
    }
}

internal sealed class RetireBackup(Backups backups) : IJobHandler
{
    public string Kind => "retire-backup";
    public Task Run(Job job, CancellationToken ct) => backups.DisposeSet(job.Target, ct);
}

internal sealed class RestoreCheck(Backups backups) : IJobHandler
{
    public string Kind => "restore-check";
    public Task Run(Job job, CancellationToken ct) => backups.Run(job, ct);
}

// Each authenticated block is bound to its set, object and ordinal. The separately
// protected manifest binds the expected object list, digests and final lengths.
internal sealed class ProtectedSet(IDataProtector protector, string set, string working)
{
    private const int BlockSize = 1024 * 1024;
    private sealed record Entry(string Name, long Length, string Checksum);
    private const string Database = "database.bak";
    private const string Index = "manifest.oc";
    public async Task Write(HashSet<string> objects, IPrivateVolume files, CancellationToken ct)
    {
        var folder = Directory.CreateDirectory(Path.Combine(working, "sealed")).FullName;
        var entries = new List<Entry>();
        var buffer = new byte[BlockSize];
        foreach (var name in objects.Prepend(Database))
        {
            var path = name == Database ? Path.Combine(working, name) : files.FilePath(Guid.ParseExact(name[..32], "N"), name[33..]);
            await using var input = File.OpenRead(path);
            await using var dest = File.Create(Path.Combine(folder, name));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long ordinal = 0;
            while (input.Position < input.Length)
            {
                var n = (int)Math.Min(input.Length - input.Position, BlockSize);
                await input.ReadExactlyAsync(buffer.AsMemory(0, n), ct);
                hash.AppendData(buffer, 0, n);
                var data = protector.CreateProtector($"{name}/{ordinal++}").Protect(buffer[..n]);
                await dest.WriteAsync(BitConverter.GetBytes(data.Length), ct);
                await dest.WriteAsync(data, ct);
            }
            entries.Add(new(name, input.Length, Convert.ToHexString(hash.GetHashAndReset())));
        }
        await File.WriteAllBytesAsync(Path.Combine(folder, Index), protector.CreateProtector(Index).Protect(JsonSerializer.SerializeToUtf8Bytes(entries)), ct);
    }

    public async Task<HashSet<string>> Restore(CancellationToken ct)
    {
        var data = await File.ReadAllBytesAsync(Path.Combine(set, Index), ct);
        var entries = JsonSerializer.Deserialize<Entry[]>(protector.CreateProtector(Index).Unprotect(data))!;
        var names = new HashSet<string>();
        foreach (var entry in entries)
        {
            Require(Path.GetFileName(entry.Name) == entry.Name && names.Add(entry.Name), "backup.inventory");
            await using var src = File.OpenRead(Path.Combine(set, entry.Name));
            await using var dest = File.Create(Path.Combine(working, entry.Name));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long ordinal = 0;
            var length = new byte[4];
            while (src.Position < src.Length)
            {
                await src.ReadExactlyAsync(length, ct);
                var n = BitConverter.ToInt32(length);
                Require(n is > 0 and <= BlockSize + 4096, "backup.size");
                var block = new byte[n];
                await src.ReadExactlyAsync(block, ct);
                var bytes = protector.CreateProtector($"{entry.Name}/{ordinal++}").Unprotect(block);
                hash.AppendData(bytes);
                await dest.WriteAsync(bytes, ct);
            }
            Require(dest.Length == entry.Length && Convert.ToHexString(hash.GetHashAndReset()) == entry.Checksum, "backup.checksum");
        }
        Require(names.Remove(Database), "backup.inventory");
        return names;
    }
}

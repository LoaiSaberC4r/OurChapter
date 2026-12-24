using Microsoft.Data.SqlClient;
namespace OurChapter.Infrastructure.Governance;

// Only generated verification databases can be restored or removed. No REPLACE,
// client-supplied paths, production target or recovery publication option exists.
internal sealed class SqlRecovery(string connection, string working, string sqlFolder)
{
    private string BackupPath => sqlFolder + (sqlFolder.Contains('/') ? "/" : Path.DirectorySeparatorChar.ToString()) + "database.bak";
    private SqlConnection Connection(string catalog) => new(new SqlConnectionStringBuilder(connection)
    { InitialCatalog = catalog, Pooling = false }.ConnectionString);
    private async Task Execute(string statement, string catalog, CancellationToken ct, params (string Name, string Value)[] args)
    {
        await using var sql = Connection(catalog);
        await sql.OpenAsync(ct);
        await using var cmd = new SqlCommand(statement, sql) { CommandTimeout = 3600 };
        cmd.Parameters.AddWithValue("@path", BackupPath);
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        try { await cmd.ExecuteNonQueryAsync(ct); }
        catch (SqlException ex)
        {
            // Never persist SQL message text, which may contain file paths and instance names.
            throw new Rule("backup.sql." + ex.Number, 503);
        }
    }
    public Task DropScratch(CancellationToken ct)
    {
        var lease = Path.GetFileName(working);
        Require(Guid.TryParseExact(lease, "N", out _), "backup.exchange");
        var name = "OurChapterCheck_" + lease;
        var prefix = sqlFolder + (sqlFolder.Contains('/') ? "/" : Path.DirectorySeparatorChar.ToString()) + name + "_";
        return Execute($"""
            IF DB_ID(N'{name}') IS NOT NULL
            BEGIN
                IF NOT EXISTS(SELECT 1 FROM sys.master_files WHERE database_id=DB_ID(N'{name}'))
                   OR EXISTS(SELECT 1 FROM sys.master_files WHERE database_id=DB_ID(N'{name}') AND LEFT(physical_name,LEN(@prefix))<>@prefix)
                    THROW 51000,'backup.exchange',1;
                DROP DATABASE [{name}];
            END
            """, "master", ct, ("@prefix", prefix));
    }

    public Task Backup(CancellationToken ct)
    {
        var source = new SqlConnectionStringBuilder(connection).InitialCatalog;
        Require(!string.IsNullOrWhiteSpace(source) && source.ToLowerInvariant() is not ("master" or "model" or "tempdb" or "msdb"));
        return Execute("BACKUP DATABASE @source TO DISK=@path WITH COPY_ONLY, CHECKSUM", "master", ct, ("@source", source));
    }
    // A copy-only log spans the active chain without truncating the operator's log.
    // SQL validates fork and LSN continuity when it applies the log. Never recover a
    // database at the wrong point if a required intervening log is unavailable.
    private async Task<string> CaptureLog(DateTimeOffset point, CancellationToken ct)
    {
        var source = new SqlConnectionStringBuilder(connection).InitialCatalog;
        var log = BackupPath + ".trn";
        await Execute("""
            IF DATEPART(TZOFFSET,SYSDATETIMEOFFSET()) <> 0 OR
               NOT EXISTS(SELECT 1 FROM sys.databases WHERE name=@source AND recovery_model_desc='FULL')
              THROW 51000,'backup.chain',1;
            BACKUP LOG @source TO DISK=@log WITH COPY_ONLY, CHECKSUM;
            RESTORE VERIFYONLY FROM DISK=@log WITH CHECKSUM;
            """, "master", ct, ("@source", source), ("@log", log));
        await using var sql = Connection("master");
        await sql.OpenAsync(ct);
        await using var header = new SqlCommand("RESTORE HEADERONLY FROM DISK=@log", sql);
        header.Parameters.AddWithValue("@log", log);
        await using var data = await header.ExecuteReaderAsync(ct);
        Require(await data.ReadAsync(ct) && data["DatabaseName"] is string db && db == source, "backup.source");
        Require(data["LastValidRestoreTime"] is DateTime, "backup.coverage");
        var end = (DateTime)data["LastValidRestoreTime"];
        Require(end >= point.UtcDateTime, "backup.time");
        return log;
    }

    public async Task Isolated(Func<OurChapterDbContext, Task> validate, CancellationToken ct, DateTimeOffset? point = null)
    {
        Require(File.Exists(Path.Combine(working, "database.bak")), "backup.exchange");
        var log = point.HasValue ? await CaptureLog(point.Value, ct) : null;
        var name = "OurChapterCheck_" + Path.GetFileName(working);
        Require(Guid.TryParseExact(Path.GetFileName(working), "N", out _), "backup.exchange");
        var moves = new List<string>();
        await using (var sql = Connection("master"))
        {
            await sql.OpenAsync(ct);
            await using var cmd = new SqlCommand("RESTORE FILELISTONLY FROM DISK=@path", sql);
            cmd.Parameters.AddWithValue("@path", BackupPath);
            await using var rows = await cmd.ExecuteReaderAsync(ct);
            while (await rows.ReadAsync(ct))
            {
                var logical = rows.GetString(0).Replace("'", "''");
                var type = rows.GetString(2);
                Require(type is "L" or "D", "backup.layout");
                var path = sqlFolder.TrimEnd('/', '\\') + (sqlFolder.Contains('/') ? "/" : Path.DirectorySeparatorChar.ToString()) +
                    name + "_" + moves.Count + (type == "L" ? ".ldf" : ".mdf");
                moves.Add($"MOVE N'{logical}' TO N'{path.Replace("'", "''")}'");
            }
        }
        await Execute("RESTORE VERIFYONLY FROM DISK=@path WITH CHECKSUM", "master", ct);
        try
        {
            var recovery = log == null ? "RESTRICTED_USER" : "NORECOVERY";
            await Execute($"RESTORE DATABASE [{name}] FROM DISK=@path WITH CHECKSUM, {recovery}, " + string.Join(", ", moves), "master", ct);
            if (log != null)
            {
                var stop = point!.Value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
                await Execute($"RESTORE LOG [{name}] FROM DISK=@log WITH CHECKSUM, STOPAT=@stop, RESTRICTED_USER, RECOVERY",
                    "master", ct, ("@log", log), ("@stop", stop));
            }
            await using var copy = new OurChapterDbContext(new DbContextOptionsBuilder<OurChapterDbContext>()
                .UseSqlServer(new SqlConnectionStringBuilder(connection) { InitialCatalog = name, Pooling = false }.ConnectionString).Options);
            await Execute("DBCC CHECKDB WITH TABLOCK, NO_INFOMSGS, ALL_ERRORMSGS", name, ct);
            await validate(copy);
        }
        finally
        {
            await DropScratch(CancellationToken.None);
        }
    }
}

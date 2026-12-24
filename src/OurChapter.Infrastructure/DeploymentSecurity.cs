using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;

namespace OurChapter.Infrastructure;

// Run before either process starts serving or consuming private work. Database
// encryption is checked live. Volume encryption belongs to the deployment and
// must be confirmed out of band by the operator mounting those volumes.
internal sealed class DeploymentSecurity(IHostEnvironment environment, IConfiguration config) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        if (!environment.IsProduction()) return;
        string Required(string name) => !string.IsNullOrWhiteSpace(config[name]) ? config[name]! :
            throw new InvalidOperationException("Production configuration required for " + name);
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        var paths = new List<string> { Required("Storage:Root"), Required("Keys:Path") };
        var certificate = Required("Keys:CertificateThumbprint");
        Check(config.GetValue<bool>("Storage:EncryptedVolumes"), "Confirm encrypted private volumes before startup.");
        if (config["Backup:Root"] != null || config.GetValue("Backup:EveryHours", 0) != 0)
        {
            paths.AddRange([Required("Backup:Root"), Required("Backup:Keys"), Required("Backup:Exchange")]);
            Check(!string.Equals(certificate, Required("Backup:CertificateThumbprint"), StringComparison.OrdinalIgnoreCase),
                "Use a separate certificate for backup keys.");
        }
        Check(paths.All(Path.IsPathFullyQualified), "Use absolute private paths.");
        var roots = paths.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) + Path.DirectorySeparatorChar).ToArray();
        Check(roots.All(p => roots.Count(q => p.StartsWith(q, StringComparison.OrdinalIgnoreCase)) == 1),
            "Keep private storage, application keys, backup sets, exchange and backup keys separate.");
        Required("Scanner:Host");
        Check(Uri.TryCreate(Required("PublicOrigin"), UriKind.Absolute, out var url) && url.Scheme == "https" && url.UserInfo == "",
            "Use an HTTPS public origin without credentials.");
        if (config.GetValue("EmailOutbox:Enabled", true))
        {
            Required("Smtp:Host");
            Required("Smtp:From");
            if (!string.IsNullOrEmpty(config["Smtp:User"])) Required("Smtp:Password");
        }
        var cs = new SqlConnectionStringBuilder(Required("ConnectionStrings:Database"));
        Check(!cs.TrustServerCertificate && cs.Encrypt != SqlConnectionEncryptOption.Optional,
            "Require authenticated SQL transport encryption.");
        await using var connection = new SqlConnection(cs.ConnectionString);
        await connection.OpenAsync(ct);
        await using var query = new SqlCommand("SELECT is_encrypted FROM sys.databases WHERE database_id = DB_ID()", connection);
        Check(await query.ExecuteScalarAsync(ct) is true, "The application database must have encryption enabled.");
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

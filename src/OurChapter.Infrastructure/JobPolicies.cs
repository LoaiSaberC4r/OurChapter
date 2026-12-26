using OurChapter.Infrastructure.Options;

namespace OurChapter.Infrastructure;

public sealed record JobPolicy(int LeaseSeconds = 120, int RenewSeconds = 30, int DeadlineSeconds = 300,
    int Attempts = 5, int BackoffSeconds = 2, int Concurrency = 4);

public sealed class JobPolicies
{
    private readonly Dictionary<string, JobPolicy> policies = new()
    {
        ["media"] = new(300, 60, 3600, 5, 4, 2),
        ["export"] = new(300, 60, 3600, 5, 5, 2),
        ["generation"] = new(180, 30, 1200, 4, 5, 2),
        ["import"] = new(300, 45, 7200, 5, 10, 2),
        ["bulk"] = new(120, 30, 1800),
        ["restore-check"] = new(600, 60, 14400, 3, 60, 1),
        ["backup"] = new(600, 60, 14400, 3, 60, 1),
        ["reconcile"] = new(300, 45, 3600, 3, 30, 1)
    };
    public JobPolicies(IConfiguration configuration, WorkerOptions? workerOptions = null)
    {
        if (workerOptions?.Profile == HostingProfile.LowResource)
        {
            foreach (var heavy in new[] { "media", "export", "generation", "import", "derivatives" })
            {
                var p = this[heavy];
                policies[heavy] = p with { Concurrency = Math.Min(p.Concurrency, workerOptions.EffectiveHeavyConcurrency) };
            }
        }
        foreach (var entry in configuration.GetSection("Jobs").GetChildren())
        {
            var p = this[entry.Key];
            var value = new JobPolicy(entry.GetValue("LeaseSeconds", p.LeaseSeconds), entry.GetValue("RenewSeconds", p.RenewSeconds),
                entry.GetValue("DeadlineSeconds", p.DeadlineSeconds), entry.GetValue("Attempts", p.Attempts),
                entry.GetValue("BackoffSeconds", p.BackoffSeconds), entry.GetValue("Concurrency", p.Concurrency));
            if (value.LeaseSeconds is < 10 or > 3600 || value.RenewSeconds < 1 || value.RenewSeconds > value.LeaseSeconds / 2 ||
                value.DeadlineSeconds is < 1 or > 86400 || value.Attempts is < 1 or > 20 || value.BackoffSeconds is < 1 or > 600 ||
                value.Concurrency is < 1 or > 32 || entry.Key == "backup" && value.Concurrency != 1)
                throw new InvalidOperationException("Invalid job policy");
            policies[entry.Key] = value;
        }
    }
    public JobPolicy this[string kind] => policies.GetValueOrDefault(kind) ?? new();
}

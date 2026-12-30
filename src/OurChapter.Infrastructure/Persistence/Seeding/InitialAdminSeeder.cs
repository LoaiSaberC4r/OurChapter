using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OurChapter.Application.Governance;
using OurChapter.Infrastructure.Options;

namespace OurChapter.Infrastructure.Persistence.Seeding;

internal sealed class InitialAdminSeeder(
    OurChapterDbContext db,
    UserManager<Account> userManager,
    IOptions<InitialAdminOptions> adminOptions,
    SecurityOptions securityOptions,
    TimeProvider clock,
    ILogger<InitialAdminSeeder> logger)
{
    public const string SeedKey = "admin:initial";
    public const string GroupName = "Admin";

    public async Task<AdminSeedResult> SeedAsync(CancellationToken ct)
    {
        var configured = adminOptions.Value;

        var existingRecord = await db.SeedRecords.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Key == SeedKey, ct);
        if (existingRecord is not null)
        {
            await LogAlreadyProvisionedAsync(existingRecord, configured, ct);
            return new AdminSeedResult(Created: false, PermissionsAssigned: 0, AdminAccountId: existingRecord.TargetId);
        }

        var (email, normalizedEmail, displayName) = ValidateInitialConfiguration(configured, securityOptions);

        var strategy = db.Database.CreateExecutionStrategy();
        var result = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var rechecked = await db.SeedRecords.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Key == SeedKey, ct);
            if (rechecked is not null)
            {
                await tx.CommitAsync(ct);
                await LogAlreadyProvisionedAsync(rechecked, configured, ct);
                return new AdminSeedResult(Created: false, PermissionsAssigned: 0, AdminAccountId: rechecked.TargetId);
            }

            // Protect all pre-existing accounts: never promote, alter, or take over an existing account.
            var existingConflict = await db.Users.AsNoTracking()
                .AnyAsync(u => u.NormalizedEmail == normalizedEmail || u.NormalizedUserName == normalizedEmail, ct);
            if (existingConflict)
            {
                logger.LogError(
                    "Initial administrator bootstrap conflict: an existing account already matches the configured InitialAdmin:Email. Existing accounts are never promoted or modified automatically.");
                throw new InvalidOperationException(
                    "Initial administrator bootstrap conflict: an existing account already uses the configured InitialAdmin:Email. Existing accounts are never promoted automatically. Configure a distinct InitialAdmin:Email for the dedicated initial administrator or disable DatabaseInitialization:Seeding:Admin.");
            }

            var admin = new Account
            {
                Id = Guid.CreateVersion7(),
                Email = email,
                UserName = email,
                DisplayName = displayName,
                EmailConfirmed = true,
                LockoutEnabled = true,
                Suspended = false,
                ErasureRequested = false,
                Language = "en",
                Zone = "UTC",
                NotifyEmail = false,
                Muted = []
            };

            var createResult = await userManager.CreateAsync(admin, configured.Password);
            if (!createResult.Succeeded)
            {
                var reasons = string.Join("; ", createResult.Errors.Select(e => $"{e.Code}: {e.Description}"));
                logger.LogError(
                    "Initial administrator creation failed Identity validation ({ValidationErrors}).",
                    reasons);
                throw new InvalidOperationException(
                    $"Initial administrator account failed Identity validation: {reasons}");
            }

            foreach (var permission in AdminPermissions.All)
            {
                db.UserClaims.Add(new IdentityUserClaim<Guid>
                {
                    UserId = admin.Id,
                    ClaimType = AdminPermissions.ClaimType,
                    ClaimValue = permission
                });
            }

            var now = clock.GetUtcNow();
            db.SeedRecords.Add(new SeedRecord
            {
                Key = SeedKey,
                Group = GroupName,
                TargetId = admin.Id,
                Metadata = normalizedEmail,
                AppliedAtUtc = now
            });

            db.Audits.Add(new Audit
            {
                UserId = Guid.Empty,
                Target = admin.Id,
                ResourceType = "account",
                Fields = $"initial-admin,permissions:{AdminPermissions.All.Length}",
                Action = "admin.bootstrap.account",
                At = now
            });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new AdminSeedResult(
                Created: true,
                PermissionsAssigned: AdminPermissions.All.Length,
                AdminAccountId: admin.Id);
        });

        if (result.Created)
        {
            logger.LogInformation(
                "Initial administrator created. Administrative permissions assigned: {PermissionCount}.",
                result.PermissionsAssigned);
        }

        return result;
    }

    private async Task LogAlreadyProvisionedAsync(SeedRecord existingRecord, InitialAdminOptions configured, CancellationToken ct)
    {
        var trackedAccount = existingRecord.TargetId is Guid adminId
            ? await db.Users.AsNoTracking()
                .Where(u => u.Id == adminId)
                .Select(u => new { u.Id, u.NormalizedEmail })
                .SingleOrDefaultAsync(ct)
            : null;

        if (trackedAccount is null)
        {
            logger.LogWarning(
                "Initial administrator was previously provisioned and is no longer present in identity.AspNetUsers; skipping automatic recreation to preserve administrative deletion decisions.");
            return;
        }

        if (!string.IsNullOrWhiteSpace(configured.Email))
        {
            var configuredNormalized = configured.Email.Trim().ToUpperInvariant();
            if (!string.Equals(configuredNormalized, existingRecord.Metadata, StringComparison.Ordinal) &&
                !string.Equals(configuredNormalized, trackedAccount.NormalizedEmail, StringComparison.Ordinal))
            {
                logger.LogWarning(
                    "Initial administrator was already provisioned. Configured InitialAdmin:Email differs from the previously provisioned administrator; ignoring configuration email change and not creating another privileged account.");
            }
        }

        logger.LogInformation("Initial administrator already provisioned. Existing administrator permissions preserved.");
    }

    private static (string Email, string NormalizedEmail, string DisplayName) ValidateInitialConfiguration(
        InitialAdminOptions options,
        SecurityOptions security)
    {
        var rawEmail = options.Email?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(rawEmail) ||
            rawEmail.Length > 256 ||
            rawEmail.Any(char.IsControl) ||
            !MailAddress.TryCreate(rawEmail, out var parsed) ||
            !string.Equals(parsed.Address, rawEmail, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Invalid InitialAdmin:Email configuration. Provide a valid email address for initial administrator bootstrap or disable DatabaseInitialization:Seeding:Admin.");
        }

        var displayName = options.DisplayName?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > 120)
        {
            throw new InvalidOperationException(
                "Invalid InitialAdmin:DisplayName configuration. Provide a non-empty display name of at most 120 characters.");
        }

        if (string.IsNullOrEmpty(options.Password))
        {
            throw new InvalidOperationException(
                "Missing InitialAdmin:Password configuration. Configure a valid initial administrator password before first-time bootstrap or disable DatabaseInitialization:Seeding:Admin.");
        }

        if (options.Password.Length < security.MinPassword || options.Password.Length > 128)
        {
            throw new InvalidOperationException(
                $"Invalid InitialAdmin:Password configuration. Password length must be between {security.MinPassword} and 128 characters.");
        }

        return (rawEmail, rawEmail.ToUpperInvariant(), displayName);
    }
}

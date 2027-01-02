using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Domain;
using OurChapter.Infrastructure.Media;
using OurChapter.Infrastructure.Persistence;
using OurChapter.Infrastructure.Persistence.Seeding;
using OurChapter.Infrastructure.Persistence.Seeding.Data;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private sealed class CapturingLogSink : ILogEventSink
    {
        private readonly ConcurrentQueue<string> messages = new();

        public IReadOnlyCollection<string> Messages => messages.ToArray();

        public void Emit(LogEvent logEvent)
        {
            var line = $"[{logEvent.Level}] {logEvent.RenderMessage()}";
            if (logEvent.Exception is not null)
            {
                line += " | EX: " + logEvent.Exception;
            }
            messages.Enqueue(line);
        }
    }

    private string NewDisposableDatabaseConnection(string prefix)
    {
        var baseCs = app.Services.GetRequiredService<IConfiguration>().GetConnectionString("Database")!;
        return new SqlConnectionStringBuilder(baseCs)
        {
            InitialCatalog = $"{prefix}_{Guid.NewGuid():N}"
        }.ConnectionString;
    }

    private static async Task DropDisposableDatabaseAsync(string connectionString)
    {
        try
        {
            await using var cleanup = new OurChapterDbContext(
                new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(connectionString).Options);
            await cleanup.Database.EnsureDeletedAsync(CancellationToken.None);
        }
        catch { }
    }

    private WebApplicationFactory<Program> CreateSeedHost(
        string connectionString,
        bool applyMigrations,
        bool applySeeding,
        string adminEmail = "",
        string adminPassword = "",
        string adminDisplayName = "OurChapter Admin",
        bool seedAdmin = true,
        bool seedCategories = true,
        bool seedStudio = true,
        bool seedFonts = true,
        bool seedSpaceThemes = true,
        bool seedSettings = true,
        CapturingLogSink? logSink = null) =>
        app.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Database", connectionString);
            b.UseSetting("DatabaseInitialization:ApplyMigrationsOnStartup", applyMigrations.ToString());
            b.UseSetting("DatabaseInitialization:ApplySeedingOnStartup", applySeeding.ToString());
            b.UseSetting("DatabaseInitialization:Seeding:Admin", seedAdmin.ToString());
            b.UseSetting("DatabaseInitialization:Seeding:DefaultCategories", seedCategories.ToString());
            b.UseSetting("DatabaseInitialization:Seeding:StudioCatalog", seedStudio.ToString());
            b.UseSetting("DatabaseInitialization:Seeding:Fonts", seedFonts.ToString());
            b.UseSetting("DatabaseInitialization:Seeding:SpaceThemes", seedSpaceThemes.ToString());
            b.UseSetting("DatabaseInitialization:Seeding:PlatformSettings", seedSettings.ToString());
            b.UseSetting("InitialAdmin:Email", adminEmail);
            b.UseSetting("InitialAdmin:Password", adminPassword);
            b.UseSetting("InitialAdmin:DisplayName", adminDisplayName);
            if (logSink is not null)
            {
                b.ConfigureServices(s => s.AddSerilog((_, log) => log.MinimumLevel.Information()
                    .MinimumLevel.Override("Microsoft", LogEventLevel.Fatal)
                    .MinimumLevel.Override("System", LogEventLevel.Warning)
                    .WriteTo.Sink(logSink)));
            }
        });

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OurChapter.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    // ET-01 — Fresh Database Initialization
    [Fact]
    public async Task ET01_FreshDatabaseInitialization()
    {
        var cs = NewDisposableDatabaseConnection("OC_SeedET01");
        const string adminEmail = "superadmin@ourchapter.test";
        const string adminPassword = "BootstrapAdmin!Password2026";
        try
        {
            await using var host = CreateSeedHost(cs, applyMigrations: true, applySeeding: true, adminEmail, adminPassword);
            using var client = host.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);

            await using (var scope = host.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
                Assert.False(db.Database.HasPendingModelChanges());

                // Initial SuperAdmin verification
                var admin = await db.Users.AsNoTracking().SingleAsync(Ct);
                Assert.Equal(adminEmail, admin.Email);
                Assert.Equal(adminEmail.ToUpperInvariant(), admin.NormalizedEmail);
                Assert.Equal("OurChapter Admin", admin.DisplayName);
                Assert.True(admin.EmailConfirmed);
                Assert.False(admin.Suspended);
                Assert.False(admin.ErasureRequested);
                Assert.Empty(await db.Members.AsNoTracking().ToListAsync(Ct));
                Assert.Empty(await db.Spaces.AsNoTracking().ToListAsync(Ct));
                Assert.Empty(await db.EmailOutboxMessages.AsNoTracking().ToListAsync(Ct));

                // All 14 administrative permission claims
                var claims = await db.UserClaims.AsNoTracking()
                    .Where(c => c.UserId == admin.Id && c.ClaimType == AdminPermissions.ClaimType)
                    .Select(c => c.ClaimValue!)
                    .Order()
                    .ToArrayAsync(Ct);
                Assert.Equal(14, claims.Length);
                Assert.Equal(AdminPermissions.All.Order().ToArray(), claims);

                // Catalog counts & validation
                var catalog = await db.Catalog.AsNoTracking().ToListAsync(Ct);
                Assert.Equal(103, catalog.Count);
                Assert.All(catalog, item =>
                {
                    Assert.True(item.Published);
                    Assert.Equal(1, item.Version);
                    Assert.True((item.Definition?.Length ?? 0) <= 65536);
                    Layouts.ValidateCatalog(item.Kind, item.Definition);
                });

                var byKind = catalog.GroupBy(x => x.Kind).ToDictionary(g => g.Key, g => g.ToList());
                Assert.Equal(20, byKind["category"].Count);
                Assert.Equal(10, byKind["template"].Count);
                Assert.Equal(8, byKind["theme"].Count);
                Assert.Equal(8, byKind["frame"].Count);
                Assert.Equal(12, byKind["sticker"].Count);
                Assert.Equal(8, byKind["decoration"].Count);
                Assert.Equal(10, byKind["background"].Count);
                Assert.Equal(18, byKind["font"].Count);
                Assert.Equal(6, byKind["space-theme"].Count);
                Assert.Equal(3, byKind["setting"].Count);

                // Every default category has valid distinct artwork & non-overlapping normalized names
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                var distinctArtwork = new HashSet<string>(StringComparer.Ordinal);
                foreach (var cat in byKind["category"])
                {
                    var style = CategoryStyle.Parse(cat.Definition);
                    Assert.False(string.IsNullOrWhiteSpace(style.Icon));
                    Assert.False(string.IsNullOrWhiteSpace(style.Color));
                    Assert.False(string.IsNullOrWhiteSpace(style.Artwork));
                    CatalogArtwork.Verify(style.Artwork!);
                    Assert.True(distinctArtwork.Add(style.Artwork!));
                    Assert.True(seenKeys.Add(SearchText.Key(cat.English)));
                    Assert.True(seenKeys.Add(SearchText.Key(cat.Arabic)));
                }
                Assert.Equal(20, distinctArtwork.Count);

                // Verify settings preserve active default behavior (enabled = true)
                var settingFlags = byKind["setting"]
                    .Select(s => JsonSerializer.Deserialize<FeatureSwitch>(s.Definition!, JsonSerializerOptions.Web)!)
                    .ToDictionary(s => s.Key, s => s.Enabled);
                Assert.Equal(true, settingFlags["generation"]);
                Assert.Equal(true, settingFlags["import"]);
                Assert.Equal(true, settingFlags["bulk"]);
            }

            // Authenticate via real login workflow & verify SuperAdmin can access protected admin endpoints
            var loginRes = await client.PostAsJsonAsync(Api + "auth/login", new Login(adminEmail, adminPassword), Ct);
            var pair = (await loginRes.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AuthPair>(Ct))!;
            client.DefaultRequestHeaders.Authorization = new("Bearer", pair.AccessToken);

            var grants = await client.GetFromJsonAsync<string[]>(Api + "admin/permissions", Ct);
            Assert.Equal(14, grants!.Length);
            var adminCatalog = await client.GetFromJsonAsync<CatalogView[]>(Api + "admin/catalog", Ct);
            Assert.Equal(100, adminCatalog!.Length);
            var adminSettings = await client.GetFromJsonAsync<CatalogView[]>(Api + "admin/settings", Ct);
            Assert.Equal(3, adminSettings!.Length);
        }
        finally
        {
            await DropDisposableDatabaseAsync(cs);
        }
    }

    // ET-02 — Idempotency & Existing Data Preservation
    [Fact]
    public async Task ET02_IdempotencyAndExistingDataPreservation()
    {
        var cs = NewDisposableDatabaseConnection("OC_SeedET02");
        const string adminEmail = "admin-idem@ourchapter.test";
        const string initialPassword = "InitialAdmin!Password2026";
        const string rotatedPassword = "RotatedAdmin!Password2026";
        const string ordinaryEmail = "ordinary@ourchapter.test";
        Guid editedCategoryId;
        Guid unpublishedThemeId;
        Guid adminId;
        Guid ordinaryUserId;
        try
        {
            // First initialization
            await using (var firstHost = CreateSeedHost(cs, true, true, adminEmail, initialPassword))
            {
                _ = firstHost.CreateClient();
                await using var scope = firstHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Account>>();

                // Create an existing ordinary verified user
                var ordinary = new Account
                {
                    Id = Guid.CreateVersion7(),
                    Email = ordinaryEmail,
                    UserName = ordinaryEmail,
                    DisplayName = "Ordinary User",
                    EmailConfirmed = true,
                    LockoutEnabled = true
                };
                Assert.True((await userManager.CreateAsync(ordinary, "OrdinaryUser!Password2026")).Succeeded);
                ordinaryUserId = ordinary.Id;

                // Modify an existing seeded category
                var travel = await db.Catalog.SingleAsync(x => x.Kind == "category" && x.English == "Travel", Ct);
                editedCategoryId = travel.Id;
                travel.Update(travel.Version, "Journeys & Trips", "رحلاتنا", """{"icon":"compass","color":"#112233"}""", true);

                // Unpublish an existing catalog item
                var theme = await db.Catalog.SingleAsync(x => x.Kind == "theme" && x.English == "Vintage", Ct);
                unpublishedThemeId = theme.Id;
                theme.Update(theme.Version, theme.English, theme.Arabic, theme.Definition, published: false);

                // Change admin password and revoke one permission
                var admin = await userManager.FindByEmailAsync(adminEmail);
                Assert.NotNull(admin);
                adminId = admin!.Id;
                Assert.True((await userManager.ChangePasswordAsync(admin, initialPassword, rotatedPassword)).Succeeded);
                var auditClaim = await db.UserClaims.SingleAsync(
                    c => c.UserId == adminId && c.ClaimType == AdminPermissions.ClaimType && c.ClaimValue == "audit.read", Ct);
                db.UserClaims.Remove(auditClaim);
                await db.SaveChangesAsync(Ct);
            }

            // Second initialization with cleared password and changed email (must NOT create a 2nd admin or reset anything)
            var logs = new CapturingLogSink();
            await using (var secondHost = CreateSeedHost(
                cs, true, true,
                adminEmail: "different-admin@ourchapter.test",
                adminPassword: "",
                logSink: logs))
            {
                using var client = secondHost.CreateClient();

                // Rotated password works; original bootstrap password does NOT
                Assert.Equal(HttpStatusCode.Unauthorized,
                    (await client.PostAsJsonAsync(Api + "auth/login", new Login(adminEmail, initialPassword), Ct)).StatusCode);
                (await client.PostAsJsonAsync(Api + "auth/login", new Login(adminEmail, rotatedPassword), Ct)).EnsureSuccessStatusCode();

                await using var scope = secondHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();

                Assert.Equal(103, await db.Catalog.CountAsync(Ct));
                Assert.Equal(2, await db.Users.CountAsync(Ct));

                // Revoked permission NOT restored
                var remainingClaims = await db.UserClaims
                    .Where(c => c.UserId == adminId && c.ClaimType == AdminPermissions.ClaimType)
                    .Select(c => c.ClaimValue!)
                    .ToListAsync(Ct);
                Assert.Equal(13, remainingClaims.Count);
                Assert.DoesNotContain("audit.read", remainingClaims);

                // Category edit & unpublished theme preserved
                var travelAfter = await db.Catalog.AsNoTracking().SingleAsync(x => x.Id == editedCategoryId, Ct);
                Assert.Equal("Journeys & Trips", travelAfter.English);
                Assert.Equal("رحلاتنا", travelAfter.Arabic);
                Assert.Equal("""{"icon":"compass","color":"#112233"}""", travelAfter.Definition);

                var themeAfter = await db.Catalog.AsNoTracking().SingleAsync(x => x.Id == unpublishedThemeId, Ct);
                Assert.False(themeAfter.Published);

                // Ordinary user completely unmodified
                Assert.Equal(0, await db.UserClaims.CountAsync(c => c.UserId == ordinaryUserId, Ct));
                Assert.Contains(logs.Messages, m => m.Contains("InitialAdmin:Email differs", StringComparison.Ordinal));

                // Also test: unpublishing ALL default categories & suspending admin must be preserved on restart
                var allCategories = await db.Catalog.Where(x => x.Kind == "category").ToListAsync(Ct);
                foreach (var c in allCategories) c.Update(c.Version, c.English, c.Arabic, c.Definition, published: false);
                var adminRow = await db.Users.SingleAsync(u => u.Id == adminId, Ct);
                adminRow.Suspended = true;
                await db.SaveChangesAsync(Ct);
            }

            var logs3 = new CapturingLogSink();
            await using (var thirdHost = CreateSeedHost(cs, true, true, adminEmail: "", adminPassword: "", logSink: logs3))
            {
                _ = thirdHost.CreateClient();
                await using var scope = thirdHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.Equal(0, await db.Catalog.CountAsync(x => x.Kind == "category" && x.Published, Ct));
                Assert.Equal(103, await db.Catalog.CountAsync(Ct));
                Assert.True((await db.Users.AsNoTracking().SingleAsync(u => u.Id == adminId, Ct)).Suspended);
                Assert.Contains(logs3.Messages, m => m.Contains("catalog.unavailable", StringComparison.Ordinal));
            }
        }
        finally
        {
            await DropDisposableDatabaseAsync(cs);
        }
    }

    // ET-03 — Initialization Configuration Matrix
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ET03_InitializationConfigurationMatrix(bool applyMigrations, bool applySeeding)
    {
        var cs = NewDisposableDatabaseConnection($"OC_SeedET03_{(applyMigrations ? "M1" : "M0")}_{(applySeeding ? "S1" : "S0")}");
        const string adminEmail = "matrix-admin@ourchapter.test";
        const string adminPassword = "MatrixAdmin!Password2026";
        try
        {
            if (applyMigrations && applySeeding)
            {
                // Also verify selective individual group disabling: Admin=false (empty credentials allowed) & Fonts=false
                await using (var selective = CreateSeedHost(cs, true, true, adminEmail: "", adminPassword: "", seedAdmin: false, seedFonts: false))
                {
                    _ = selective.CreateClient();
                    await using var scope = selective.Services.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                    Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
                    Assert.Equal(0, await db.Users.CountAsync(Ct));
                    Assert.Equal(0, await db.Catalog.CountAsync(x => x.Kind == "font", Ct));
                    Assert.Equal(85, await db.Catalog.CountAsync(Ct));
                }

                // Now re-run with 0 pending migrations and all groups enabled: remaining groups (Admin + Fonts) must run!
                await using var full = CreateSeedHost(cs, true, true, adminEmail, adminPassword);
                _ = full.CreateClient();
                await using var scope2 = full.Services.CreateAsyncScope();
                var db2 = scope2.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.Equal(1, await db2.Users.CountAsync(Ct));
                Assert.Equal(18, await db2.Catalog.CountAsync(x => x.Kind == "font", Ct));
                Assert.Equal(103, await db2.Catalog.CountAsync(Ct));
            }
            else if (applyMigrations && !applySeeding)
            {
                // Migrations only: empty credentials are NOT required and no seed data is written
                await using var host = CreateSeedHost(cs, true, false, adminEmail: "", adminPassword: "");
                _ = host.CreateClient();
                await using var scope = host.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
                Assert.Equal(0, await db.Users.CountAsync(Ct));
                Assert.Equal(0, await db.Catalog.CountAsync(Ct));
            }
            else if (!applyMigrations && applySeeding)
            {
                // Against missing/unmigrated DB: fails clearly without creating or migrating database
                await using (var unmigratedHost = CreateSeedHost(cs, false, true, adminEmail, adminPassword))
                {
                    Assert.ThrowsAny<Exception>(() => unmigratedHost.CreateClient());
                }

                // Apply migrations externally, then verify seeding runs cleanly with ApplyMigrationsOnStartup = false
                await using (var migrateDb = new OurChapterDbContext(new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(cs).Options))
                {
                    await migrateDb.Database.MigrateAsync(Ct);
                }

                await using var seededHost = CreateSeedHost(cs, false, true, adminEmail, adminPassword);
                _ = seededHost.CreateClient();
                await using var scope = seededHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.Equal(1, await db.Users.CountAsync(Ct));
                Assert.Equal(103, await db.Catalog.CountAsync(Ct));
            }
            else
            {
                // Both disabled: no DB connection/creation/migration/seeding at all
                await using var skippedHost = CreateSeedHost(cs, false, false, adminEmail: "", adminPassword: "");
                _ = skippedHost.CreateClient();
                await using var scope = skippedHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.False(await db.Database.CanConnectAsync(Ct));
            }
        }
        finally
        {
            await DropDisposableDatabaseAsync(cs);
        }
    }

    // ET-04 — Existing Database & Administrator Protection
    [Fact]
    public async Task ET04_ExistingDatabaseAndAdministratorProtection()
    {
        var cs = NewDisposableDatabaseConnection("OC_SeedET04");
        const string user1Email = "partner1@ourchapter.test";
        const string user2Email = "partner2@ourchapter.test";
        const string distinctAdminEmail = "dedicated-admin@ourchapter.test";
        const string adminPassword = "DedicatedAdmin!Password2026";
        Guid user1Id;
        Guid existingCustomSettingId;
        try
        {
            // Prepare an existing migrated database with 2 ordinary verified users + scripts/studio-catalog.sql + custom disabled setting
            await using (var setupHost = CreateSeedHost(cs, applyMigrations: true, applySeeding: false))
            {
                _ = setupHost.CreateClient();
                await using var scope = setupHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Account>>();

                var u1 = new Account { Id = Guid.CreateVersion7(), Email = user1Email, UserName = user1Email, DisplayName = "Partner One", EmailConfirmed = true, LockoutEnabled = true };
                var u2 = new Account { Id = Guid.CreateVersion7(), Email = user2Email, UserName = user2Email, DisplayName = "Partner Two", EmailConfirmed = true, LockoutEnabled = true };
                Assert.True((await userManager.CreateAsync(u1, "OrdinaryOne!Password2026")).Succeeded);
                Assert.True((await userManager.CreateAsync(u2, "OrdinaryTwo!Password2026")).Succeeded);
                user1Id = u1.Id;

                // Execute actual scripts/studio-catalog.sql against this database
                var sqlScript = await File.ReadAllTextAsync(Path.Combine(FindRepoRoot(), "scripts", "studio-catalog.sql"), Ct);
                await using (var conn = new SqlConnection(cs))
                {
                    await conn.OpenAsync(Ct);
                    await using var cmd = new SqlCommand(sqlScript, conn);
                    await cmd.ExecuteNonQueryAsync(Ct);
                }
                Assert.Equal(16, await db.Catalog.CountAsync(Ct));

                // Also add a pre-existing equivalent platform setting with a custom ID and disabled=false
                var disabledGeneration = CatalogItem.Create("setting", "Custom Gen Switch", "توليد مخصص", """{"key":"generation","enabled":false}""");
                existingCustomSettingId = disabledGeneration.Id;
                db.Catalog.Add(disabledGeneration);
                await db.SaveChangesAsync(Ct);
            }

            // Attempt 1: configured InitialAdmin:Email matches an existing ordinary user -> MUST reject and NOT elevate!
            await using (var conflictHost = CreateSeedHost(cs, applyMigrations: false, applySeeding: true, adminEmail: user1Email, adminPassword: adminPassword))
            {
                var ex = Assert.ThrowsAny<Exception>(() => conflictHost.CreateClient());
                Assert.Contains("conflict", ex.ToString(), StringComparison.OrdinalIgnoreCase);
            }

            await using (var verifyConflictDb = new OurChapterDbContext(new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(cs).Options))
            {
                Assert.Equal(0, await verifyConflictDb.UserClaims.CountAsync(c => c.UserId == user1Id, Ct));
                Assert.Equal(2, await verifyConflictDb.Users.CountAsync(Ct));
            }

            // Attempt 2: configure a distinct initial administrator -> succeeds, preserves all existing records!
            await using (var host = CreateSeedHost(cs, applyMigrations: false, applySeeding: true, adminEmail: distinctAdminEmail, adminPassword: adminPassword))
            {
                _ = host.CreateClient();
                await using var scope = host.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();

                Assert.Equal(3, await db.Users.CountAsync(Ct));
                Assert.Equal(0, await db.UserClaims.CountAsync(c => c.UserId == user1Id, Ct));

                var admin = await db.Users.SingleAsync(u => u.NormalizedEmail == distinctAdminEmail.ToUpperInvariant(), Ct);
                Assert.Equal(14, await db.UserClaims.CountAsync(c => c.UserId == admin.Id && c.ClaimType == AdminPermissions.ClaimType, Ct));

                // All 16 SQL script IDs preserved, 0 duplicates, total 103 catalog items
                Assert.Equal(103, await db.Catalog.CountAsync(Ct));
                var existingIds = (await db.Catalog.Select(x => x.Id).ToListAsync(Ct)).ToHashSet();
                foreach (var studioEntry in StudioCatalogSeedData.Entries)
                {
                    Assert.Contains(studioEntry.Id, existingIds);
                }

                // Pre-existing disabled generation setting preserved (NOT overwritten or duplicated)
                var generationSettings = await db.Catalog.Where(x => x.Kind == "setting" && x.Definition != null && x.Definition.Contains("generation")).ToListAsync(Ct);
                var preserved = Assert.Single(generationSettings);
                Assert.Equal(existingCustomSettingId, preserved.Id);
                Assert.Contains("false", preserved.Definition!, StringComparison.OrdinalIgnoreCase);

                // Rename preserved custom setting and restart: must NOT duplicate!
                preserved.Update(preserved.Version, "Renamed Gen Switch", "توليد معدل", preserved.Definition, true);
                await db.SaveChangesAsync(Ct);
            }

            await using (var restartHost = CreateSeedHost(cs, false, true, distinctAdminEmail, ""))
            {
                _ = restartHost.CreateClient();
                await using var scope = restartHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.Equal(103, await db.Catalog.CountAsync(Ct));
            }
        }
        finally
        {
            await DropDisposableDatabaseAsync(cs);
        }
    }

    // ET-05 — Couple Space Creation Regression
    [Fact]
    public async Task ET05_CoupleSpaceCreationRegression()
    {
        var cs = NewDisposableDatabaseConnection("OC_SeedET05");
        const string adminEmail = "space-admin@ourchapter.test";
        const string adminPassword = "SpaceAdmin!Password2026";
        const string userEmail = "couple-founder@ourchapter.test";
        const string userPassword = "CoupleFounder!Password2026";
        Guid spaceId;
        Guid renamedSpaceCategoryId;
        try
        {
            await using (var host = CreateSeedHost(cs, applyMigrations: true, applySeeding: true, adminEmail, adminPassword))
            {
                using var client = host.CreateClient();

                // Register, verify, and sign in an ordinary user
                (await client.PostAsJsonAsync(Api + "auth/register", new Register(userEmail, userPassword), Ct)).EnsureSuccessStatusCode();
                string code;
                await using (var scope = host.Services.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                    var msg = await db.EmailOutboxMessages.Where(x => x.RecipientEmail == userEmail.ToUpperInvariant())
                        .OrderByDescending(x => x.CreatedOnUtc).FirstAsync(Ct);
                    var text = Infrastructure.Email.Envelope
                        .For(scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>(), msg.IdempotencyKey, msg.RecipientEmail)
                        .Unprotect(msg.TextBody!);
                    code = text.Split(' ').Last();
                }
                (await client.PostAsJsonAsync(Api + "auth/verify/confirm", new Proof(userEmail, code), Ct)).EnsureSuccessStatusCode();
                var login = (await (await client.PostAsJsonAsync(Api + "auth/login", new Login(userEmail, userPassword), Ct))
                    .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AuthPair>(Ct))!;
                client.DefaultRequestHeaders.Authorization = new("Bearer", login.AccessToken);

                var profile = (await client.GetFromJsonAsync<Profile>(Api + "account", Ct))!;

                // Prepare a ready staged photo
                Guid stagedPhotoId;
                await using (var scope = host.Services.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                    var image = Convert.FromBase64String("/9j/4AAQSkZJRgABAgAAAQABAAD//gAPTGF2YzYzLjEuMTAwAP/bAEMACAQEBAQEBQUFBQUFBgYGBgYGBgYGBgYGBgcHBwgICAcHBwYGBwcICAgICQkJCAgICAkJCgoKDAwLCw4ODhERFP/EAE0AAQEAAAAAAAAAAAAAAAAAAAAHAQEBAQAAAAAAAAAAAAAAAAAABQcQAQAAAAAAAAAAAAAAAAAAAAARAQAAAAAAAAAAAAAAAAAAAAD/wAARCABAAEADASIAAhEAAxEA/9oADAMBAAIRAxEAPwCOAN/SgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAH/2Q==");
                    var photo = Asset.Start(profile.Id, null, "staged", "image/jpeg", image.Length, DateTimeOffset.UtcNow);
                    photo.Append(0, image.Length);
                    photo.Process(64, 64);
                    var files = scope.ServiceProvider.GetRequiredService<PrivateStorage>();
                    foreach (var variant in new[] { "original", "thumb" })
                        await File.WriteAllBytesAsync(files.FilePath(photo.Id, variant), image, Ct);
                    db.Assets.Add(photo);
                    await db.SaveChangesAsync(Ct);
                    stagedPhotoId = photo.Id;
                }

                // POST /api/v1/space must succeed (no 503 catalog.unavailable!)
                var spaceResponse = await client.PostAsJsonAsync(Api + "space", new Personalize("Our Story", stagedPhotoId, new DateOnly(2024, 6, 15)), Ct);
                Assert.Equal(HttpStatusCode.OK, spaceResponse.StatusCode);
                var receipt = (await spaceResponse.Content.ReadFromJsonAsync<Receipt>(Ct))!;
                spaceId = receipt.Id;

                // All 20 default categories copied into the space with valid PNG artwork
                var spaceCategories = (await client.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!;
                Assert.Equal(20, spaceCategories.Length);
                Assert.All(spaceCategories, c =>
                {
                    Assert.True(c.IsDefault);
                    Assert.StartsWith("data:image/png;base64,", c.Representative, StringComparison.Ordinal);
                });

                // Modify a space-specific category and verify global catalog is untouched
                var target = spaceCategories[0];
                renamedSpaceCategoryId = target.Id;
                var editRes = await client.PutAsJsonAsync(Api + "categories/" + target.Id,
                    new CategoryInput("Custom Space Name", null, target.Position, false, target.Version, "star", "#223344", "Local edit"), Ct);
                editRes.EnsureSuccessStatusCode();

                await using (var scope = host.Services.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                    var dbCategories = await db.Categories.IgnoreQueryFilters(["ActorVisibility"])
                        .Where(c => c.SpaceId == spaceId).ToListAsync(Ct);
                    Assert.Equal(20, dbCategories.Count);
                    Assert.All(dbCategories, c => Assert.Equal(spaceId, c.SpaceId));
                    Assert.DoesNotContain(await db.Catalog.AsNoTracking().ToListAsync(Ct),
                        c => c.English == "Custom Space Name");
                }
            }

            // Re-run initialization: existing Couple Space categories must remain untouched!
            await using (var restarted = CreateSeedHost(cs, true, true, adminEmail, ""))
            {
                _ = restarted.CreateClient();
                await using var scope = restarted.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var preserved = await db.Categories.IgnoreQueryFilters(["ActorVisibility"])
                    .SingleAsync(c => c.SpaceId == spaceId && c.Id == renamedSpaceCategoryId, Ct);
                Assert.Equal("Custom Space Name", preserved.Name);
                Assert.Equal(20, await db.Categories.IgnoreQueryFilters(["ActorVisibility"])
                    .CountAsync(c => c.SpaceId == spaceId, Ct));
            }
        }
        finally
        {
            await DropDisposableDatabaseAsync(cs);
        }
    }

    // ET-06 — Concurrent Initialization
    [Fact]
    public async Task ET06_ConcurrentInitialization()
    {
        var cs = NewDisposableDatabaseConnection("OC_SeedET06");
        const string adminEmail = "concurrent-admin@ourchapter.test";
        const string adminPassword = "ConcurrentAdmin!Password2026";
        try
        {
            await using var hostA = CreateSeedHost(cs, true, true, adminEmail, adminPassword);
            await using var hostB = CreateSeedHost(cs, true, true, adminEmail, adminPassword);

            // Start two independent API hosts simultaneously against the same uncreated SQL Server database
            await Task.WhenAll(
                Task.Run(() => { using var c = hostA.CreateClient(); }, Ct),
                Task.Run(() => { using var c = hostB.CreateClient(); }, Ct));

            await using var scope = hostA.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
            Assert.Equal(1, await db.Users.CountAsync(Ct));
            Assert.Equal(14, await db.UserClaims.CountAsync(c => c.ClaimType == AdminPermissions.ClaimType, Ct));
            Assert.Equal(103, await db.Catalog.CountAsync(Ct));
            Assert.Equal(107, await db.SeedRecords.CountAsync(Ct));
        }
        finally
        {
            await DropDisposableDatabaseAsync(cs);
        }
    }

    // ET-07 — Failure & Safe Retry
    [Fact]
    public async Task ET07_FailureAndSafeRetry()
    {
        var cs = NewDisposableDatabaseConnection("OC_SeedET07");
        const string adminEmail = "retry-admin@ourchapter.test";
        const string weakSecret = "ShortSecret";
        const string validSecret = "SafeRetryAdmin!Password2026";
        try
        {
            // 1. Simulate weak/invalid first-time credentials: migrations complete, seeding fails cleanly, secret never logged
            var failureLogs = new CapturingLogSink();
            await using (var failingHost = CreateSeedHost(cs, true, true, adminEmail, weakSecret, logSink: failureLogs))
            {
                var ex = Assert.ThrowsAny<Exception>(() => failingHost.CreateClient());
                Assert.DoesNotContain(weakSecret, ex.ToString(), StringComparison.Ordinal);
            }
            Assert.NotEmpty(failureLogs.Messages);
            Assert.Contains(failureLogs.Messages, m => m.Contains("Database initialization failed", StringComparison.Ordinal));
            Assert.DoesNotContain(failureLogs.Messages, m => m.Contains(weakSecret, StringComparison.Ordinal));

            await using (var checkDb = new OurChapterDbContext(new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(cs).Options))
            {
                // Migrations completed, but NO partial administrator or permissions were persisted
                Assert.Empty(await checkDb.Database.GetPendingMigrationsAsync(Ct));
                Assert.Equal(0, await checkDb.Users.CountAsync(Ct));
                Assert.Equal(0, await checkDb.UserClaims.CountAsync(Ct));
                Assert.Equal(0, await checkDb.SeedRecords.CountAsync(Ct));
            }

            // 2. Verify invalid catalog seed definition and invalid artwork are rejected cleanly with item identification
            var invalidArtworkEntry = new CatalogSeedEntry(
                "category:broken-artwork",
                Guid.NewGuid(),
                "category",
                "Broken",
                "معطل",
                """{"icon":"heart","color":"#E76F81","artwork":"data:image/png;base64,bm90LWEtcG5n"}""");
            var artEx = Assert.Throws<InvalidOperationException>(() => CatalogSeedSupport.ValidateAndBuild(invalidArtworkEntry));
            Assert.Contains("category:broken-artwork", artEx.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("bm90LWEtcG5n", artEx.Message, StringComparison.Ordinal);

            var invalidSettingEntry = new CatalogSeedEntry(
                "setting:invalid-key",
                Guid.NewGuid(),
                "setting",
                "Invalid",
                "غير صالح",
                """{"key":"unsupported","enabled":true}""");
            var defEx = Assert.Throws<InvalidOperationException>(() => CatalogSeedSupport.ValidateAndBuild(invalidSettingEntry));
            Assert.Contains("setting:invalid-key", defEx.Message, StringComparison.Ordinal);

            // 3. Correct configuration and restart against the SAME database (0 pending migrations!) -> retries and completes!
            var retryLogs = new CapturingLogSink();
            await using (var retryHost = CreateSeedHost(cs, true, true, adminEmail, validSecret, logSink: retryLogs))
            {
                using var client = retryHost.CreateClient();
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);

                var loginRes = await client.PostAsJsonAsync(Api + "auth/login", new Login(adminEmail, validSecret), Ct);
                loginRes.EnsureSuccessStatusCode();

                await using var scope = retryHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.Equal(1, await db.Users.CountAsync(Ct));
                Assert.Equal(14, await db.UserClaims.CountAsync(c => c.ClaimType == AdminPermissions.ClaimType, Ct));
                Assert.Equal(103, await db.Catalog.CountAsync(Ct));
            }
            Assert.NotEmpty(retryLogs.Messages);
            Assert.Contains(retryLogs.Messages, m => m.Contains("Initial administrator created", StringComparison.Ordinal));
            Assert.Contains(retryLogs.Messages, m => m.Contains("Database initialization completed successfully", StringComparison.Ordinal));
            Assert.DoesNotContain(retryLogs.Messages, m => m.Contains(validSecret, StringComparison.Ordinal));
            Assert.DoesNotContain(retryLogs.Messages, m => m.Contains("data:image/png;base64,", StringComparison.Ordinal));
        }
        finally
        {
            await DropDisposableDatabaseAsync(cs);
        }
    }
}

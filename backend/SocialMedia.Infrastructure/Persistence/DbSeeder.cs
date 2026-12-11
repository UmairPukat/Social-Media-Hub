using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SocialMedia.Application.Catalog;
using SocialMedia.Domain.Entities;
using SocialMedia.Domain.Modules.AppConnections.Entities;
using SocialMedia.Domain.Modules.AccountConnections.Entities;
using SocialMedia.Domain.Modules.AccountManagement.Entities;
using SocialMedia.Domain.Modules.AccountHub.Entities;
using SocialMedia.Domain.Modules.DeveloperApps.Entities;
using SocialMedia.Domain.Modules.SocialMediaAccounts.Entities;
using SocialMedia.Domain.Modules.Integrations.Entities;

namespace SocialMedia.Infrastructure.Persistence;

/// <summary>
/// Seeds platforms from <see cref="PlatformCatalog"/>, invite token, and default admin.
/// </summary>
public static class DbSeeder
{
    public static readonly Guid FacebookPlatformId = PlatformCatalog.FacebookId;
    public static readonly Guid InstagramPlatformId = PlatformCatalog.InstagramId;
    public static readonly Guid WhatsAppPlatformId = PlatformCatalog.WhatsAppId;

    /// <summary>
    /// Seeds the database, retrying on transient connection failures. This is useful in
    /// containerized environments (e.g. Railway) where the SQL Server service may not be
    /// ready yet when the API container starts.
    /// </summary>
    /// <param name="db">The database context.</param>
    /// <param name="maxAttempts">Maximum number of attempts before giving up.</param>
    /// <param name="delayBetweenAttempts">Delay to wait between failed attempts.</param>
    /// <param name="logger">Optional logger for retry diagnostics.</param>
    public static async Task SeedWithRetryAsync(
        AppDbContext db,
        int maxAttempts = 8,
        TimeSpan? delayBetweenAttempts = null,
        ILogger? logger = null)
    {
        var delay = delayBetweenAttempts ?? TimeSpan.FromSeconds(3);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await SeedAsync(db, logger);
                if (attempt > 1)
                {
                    logger?.LogInformation("Database seeding succeeded on attempt {Attempt}.", attempt);
                }
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                logger?.LogWarning(
                    ex,
                    "Database seeding attempt {Attempt}/{MaxAttempts} failed. Retrying in {Delay}s...",
                    attempt,
                    maxAttempts,
                    delay.TotalSeconds);

                await Task.Delay(delay);
            }
        }

        // Final attempt: let any exception propagate so the caller can decide how to handle it.
        await SeedAsync(db);
    }

    /// <summary>
    /// Ensures module tables exist and legacy data is migrated. Safe to run on every startup.
    /// </summary>
    public static async Task EnsureSchemaWithRetryAsync(
        AppDbContext db,
        int maxAttempts = 8,
        TimeSpan? delayBetweenAttempts = null,
        ILogger? logger = null)
    {
        var delay = delayBetweenAttempts ?? TimeSpan.FromSeconds(3);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await EnsureSchemaAsync(db, logger);
                if (attempt > 1)
                {
                    logger?.LogInformation("Database schema ensure succeeded on attempt {Attempt}.", attempt);
                }
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                logger?.LogWarning(
                    ex,
                    "Database schema ensure attempt {Attempt}/{MaxAttempts} failed. Retrying in {Delay}s...",
                    attempt,
                    maxAttempts,
                    delay.TotalSeconds);

                await Task.Delay(delay);
            }
        }

        await EnsureSchemaAsync(db, logger);
    }

    public static async Task EnsureSchemaAsync(AppDbContext db, ILogger? logger = null)
    {
        await db.Database.EnsureCreatedAsync();
        await EnsureModulePlatformCatalogAsync(db, logger);
        await EnsureAppConnectionConfigsTableAsync(db);
        await EnsureIntegrationAppConfigsTableAsync(db);
        await EnsureDeveloperAppConfigsTableAsync(db);
        await EnsureSocialMediaAccountConfigsTableAsync(db);
        await EnsureAccountConnectionConfigsTableAsync(db);
        await EnsureAccountManagementConfigsTableAsync(db);
        await EnsureAccountHubConfigsTableAsync(db);
        await EnsureConfigWebhookUrlColumnsAsync(db);

        await ModuleSchemaEnsurer.EnsureAsync(db, logger);
        await ModuleTableMigration.MigrateAndDropLegacyAsync(db, logger);
        await EnsureFacebookLeadsTableAsync(db);
        await EnsureMediaUrlLengthAsync(db, logger);
        await EnsureMessageIdLengthAsync(db, logger);
        await EnsureMultiSocialAccountPerPlatformIndexAsync(db, logger);
        await SeedModulePlatformsAsync(db);
        await db.SaveChangesAsync();
    }

    public static async Task SeedAsync(AppDbContext db, ILogger? logger = null)
    {
        await EnsureSchemaAsync(db, logger);

        if (!db.AccessTokens.Any())
        {
            db.AccessTokens.Add(new AccessToken
            {
                Token = "INVITE-SOCIALHUB-2026",
                Label = "Default invite token",
                IsUsed = false,
                ExpiresAt = DateTime.UtcNow.AddYears(1)
            });
        }

        const string adminEmail = "admin@gmail.com";
        if (!db.Users.Any(u => u.Email == adminEmail))
        {
            db.Users.Add(new User
            {
                Email = adminEmail,
                FullName = "Platform Admin",
                Role = "Admin",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@321"),
                IsActive = true
            });
        }

        await db.SaveChangesAsync();
    }

    private static async Task SeedModulePlatformsAsync(AppDbContext db)
    {
        var catalogCodes = new HashSet<string>(
            PlatformCatalog.All.Select(p => p.Code),
            StringComparer.OrdinalIgnoreCase);

        foreach (var def in PlatformCatalog.All)
        {
            SeedPlatformSet(
                db.IntegrationPlatforms,
                PlatformCatalog.IdForMenu(def.Id, MenuTypes.Integration),
                def);
            SeedPlatformSet(
                db.AppConnectionPlatforms,
                PlatformCatalog.IdForMenu(def.Id, MenuTypes.AppConnection),
                def);
            SeedPlatformSet(
                db.DeveloperAppPlatforms,
                PlatformCatalog.IdForMenu(def.Id, MenuTypes.DeveloperApp),
                def);
            SeedPlatformSet(
                db.SocialMediaAccountPlatforms,
                PlatformCatalog.IdForMenu(def.Id, MenuTypes.SocialMediaAccount),
                def);
            SeedPlatformSet(
                db.AccountConnectionPlatforms,
                PlatformCatalog.IdForMenu(def.Id, MenuTypes.AccountConnection),
                def);
            SeedPlatformSet(
                db.AccountManagementPlatforms,
                PlatformCatalog.IdForMenu(def.Id, MenuTypes.AccountManagement),
                def);
            SeedPlatformSet(
                db.AccountHubPlatforms,
                PlatformCatalog.IdForMenu(def.Id, MenuTypes.AccountHub),
                def);
        }

        foreach (var p in db.IntegrationPlatforms.Where(p => !catalogCodes.Contains(p.Code)))
            p.IsActive = false;
        foreach (var p in db.AppConnectionPlatforms.Where(p => !catalogCodes.Contains(p.Code)))
            p.IsActive = false;
        foreach (var p in db.DeveloperAppPlatforms.Where(p => !catalogCodes.Contains(p.Code)))
            p.IsActive = false;
        foreach (var p in db.SocialMediaAccountPlatforms.Where(p => !catalogCodes.Contains(p.Code)))
            p.IsActive = false;
        foreach (var p in db.AccountConnectionPlatforms.Where(p => !catalogCodes.Contains(p.Code)))
            p.IsActive = false;
        foreach (var p in db.AccountManagementPlatforms.Where(p => !catalogCodes.Contains(p.Code)))
            p.IsActive = false;
        foreach (var p in db.AccountHubPlatforms.Where(p => !catalogCodes.Contains(p.Code)))
            p.IsActive = false;

        await Task.CompletedTask;
    }

    private static void SeedPlatformSet(
        DbSet<IntegrationPlatform> set,
        Guid id,
        PlatformDefinition def)
    {
        var existing = set.Local.FirstOrDefault(p => p.Id == id) ?? set.FirstOrDefault(p => p.Id == id);
        if (existing is null)
        {
            set.Add(new IntegrationPlatform { Id = id, Name = def.Name, Code = def.Code, Icon = def.Icon, IsActive = true });
            return;
        }
        existing.Name = def.Name;
        existing.Code = def.Code;
        existing.Icon = def.Icon;
        existing.IsActive = true;
    }

    private static void SeedPlatformSet(
        DbSet<AppConnectionPlatform> set,
        Guid id,
        PlatformDefinition def)
    {
        var existing = set.Local.FirstOrDefault(p => p.Id == id) ?? set.FirstOrDefault(p => p.Id == id);
        if (existing is null)
        {
            set.Add(new AppConnectionPlatform { Id = id, Name = def.Name, Code = def.Code, Icon = def.Icon, IsActive = true });
            return;
        }
        existing.Name = def.Name;
        existing.Code = def.Code;
        existing.Icon = def.Icon;
        existing.IsActive = true;
    }

    private static void SeedPlatformSet(
        DbSet<DeveloperAppPlatform> set,
        Guid id,
        PlatformDefinition def)
    {
        var existing = set.Local.FirstOrDefault(p => p.Id == id) ?? set.FirstOrDefault(p => p.Id == id);
        if (existing is null)
        {
            set.Add(new DeveloperAppPlatform { Id = id, Name = def.Name, Code = def.Code, Icon = def.Icon, IsActive = true });
            return;
        }
        existing.Name = def.Name;
        existing.Code = def.Code;
        existing.Icon = def.Icon;
        existing.IsActive = true;
    }
    private static void SeedPlatformSet(
        DbSet<AccountConnectionPlatform> set,
        Guid id,
        PlatformDefinition def)
    {
        var existing = set.Local.FirstOrDefault(p => p.Id == id) ?? set.FirstOrDefault(p => p.Id == id);
        if (existing is null)
        {
            set.Add(new AccountConnectionPlatform { Id = id, Name = def.Name, Code = def.Code, Icon = def.Icon, IsActive = true });
            return;
        }
        existing.Name = def.Name;
        existing.Code = def.Code;
        existing.Icon = def.Icon;
        existing.IsActive = true;
    }

    private static void SeedPlatformSet(
        DbSet<AccountManagementPlatform> set,
        Guid id,
        PlatformDefinition def)
    {
        var existing = set.Local.FirstOrDefault(p => p.Id == id) ?? set.FirstOrDefault(p => p.Id == id);
        if (existing is null)
        {
            set.Add(new AccountManagementPlatform { Id = id, Name = def.Name, Code = def.Code, Icon = def.Icon, IsActive = true });
            return;
        }
        existing.Name = def.Name;
        existing.Code = def.Code;
        existing.Icon = def.Icon;
        existing.IsActive = true;
    }

    private static void SeedPlatformSet(
        DbSet<AccountHubPlatform> set,
        Guid id,
        PlatformDefinition def)
    {
        var existing = set.Local.FirstOrDefault(p => p.Id == id) ?? set.FirstOrDefault(p => p.Id == id);
        if (existing is null)
        {
            set.Add(new AccountHubPlatform { Id = id, Name = def.Name, Code = def.Code, Icon = def.Icon, IsActive = true });
            return;
        }
        existing.Name = def.Name;
        existing.Code = def.Code;
        existing.Icon = def.Icon;
        existing.IsActive = true;
    }
    private static void SeedPlatformSet(
        DbSet<SocialMediaAccountPlatform> set,
        Guid id,
        PlatformDefinition def)
    {
        var existing = set.Local.FirstOrDefault(p => p.Id == id) ?? set.FirstOrDefault(p => p.Id == id);
        if (existing is null)
        {
            set.Add(new SocialMediaAccountPlatform { Id = id, Name = def.Name, Code = def.Code, Icon = def.Icon, IsActive = true });
            return;
        }
        existing.Name = def.Name;
        existing.Code = def.Code;
        existing.Icon = def.Icon;
        existing.IsActive = true;
    }

    /// <summary>
    /// EnsureCreated does not add tables to an existing database. Facebook Leads are shared
    /// by user and module instead of copied into all seven module schemas.
    /// </summary>
    private static async Task EnsureFacebookLeadsTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "FacebookLeads" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "MenuType" character varying(64) NOT NULL,
                "PageId" character varying(64) NOT NULL,
                "PageName" character varying(300) NULL,
                "FormId" character varying(64) NULL,
                "FormName" character varying(300) NULL,
                "ExternalLeadId" character varying(64) NOT NULL,
                "SubmittedAt" timestamp with time zone NULL,
                "CustomerName" character varying(300) NULL,
                "Email" character varying(320) NULL,
                "Phone" character varying(64) NULL,
                "CampaignId" character varying(64) NULL,
                "CampaignName" character varying(300) NULL,
                "AdId" character varying(64) NULL,
                "AdName" character varying(300) NULL,
                "FieldDataJson" text NOT NULL DEFAULT '[]',
                "Status" character varying(32) NOT NULL DEFAULT 'New',
                "Notes" text NULL,
                "Source" character varying(32) NOT NULL DEFAULT 'graph',
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_FacebookLeads" PRIMARY KEY ("Id")
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_FacebookLeads_UserId_MenuType_ExternalLeadId"
                ON "FacebookLeads" ("UserId", "MenuType", "ExternalLeadId");
            """);
    }

    /// <summary>
    /// EnsureCreated does not alter existing databases — create WebhookLogs if missing.
    /// </summary>
    private static async Task EnsureWebhookLogsTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "WebhookLogs" (
                "Id" uuid NOT NULL,
                "PlatformId" uuid NULL,
                "PlatformCode" character varying(50) NOT NULL,
                "Signature" text NULL,
                "HeadersJson" text NULL,
                "PayloadJson" text NOT NULL,
                "ReceivedAt" timestamp with time zone NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_WebhookLogs" PRIMARY KEY ("Id")
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE INDEX IF NOT EXISTS "IX_WebhookLogs_ReceivedAt" ON "WebhookLogs" ("ReceivedAt");
            """);
    }

    /// <summary>
    /// Allows multiple connected social accounts per platform (e.g. two TikTok accounts) by
    /// keying uniqueness on external account id instead of user + platform alone.
    /// </summary>
    private static async Task EnsureMultiSocialAccountPerPlatformIndexAsync(AppDbContext db, ILogger? logger = null)
    {
        foreach (var prefix in new[] { "Integration", "AppConnection", "DeveloperApp", "SocialMediaAccount", "AccountConnection", "AccountManagement", "AccountHub" })
        {
            var table = $"{prefix}SocialAccounts";
            if (!await ModuleTableMigration.TableExistsAsync(db, table))
                continue;

            var legacyIndex = $"IX_{table}_UserId_PlatformId";
            var nextIndex = $"IX_{table}_UserId_PlatformId_ExternalAccountId";

            logger?.LogInformation("Ensuring multi-account index on {Table}...", table);

            try
            {
                await ExecuteModuleSqlAsync(db, $"""
                    DROP INDEX IF EXISTS "{PgIdentifier(legacyIndex)}";
                    """);

                await ExecuteModuleSqlAsync(db, $"""
                    CREATE UNIQUE INDEX IF NOT EXISTS "{PgIdentifier(nextIndex)}"
                    ON "{table}" ("UserId", "PlatformId", "ExternalAccountId");
                    """);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Skipped multi-account index on {Table}.", table);
            }
        }
    }

    /// <summary>
    /// PostgreSQL identifiers are limited to 63 bytes. Quoted names longer than that abort schema setup.
    /// </summary>
    private static string PgIdentifier(string name)
        => name.Length <= 63 ? name : name[..63];

    /// <summary>
    /// Creates each module platform table if it is missing and upserts the full catalog.
    /// Runs on its own so a later schema step cannot leave Connect empty.
    /// </summary>
    public static async Task EnsureModulePlatformCatalogAsync(AppDbContext db, ILogger? logger = null)
    {
        var prefixes = new (string Table, string MenuType)[]
        {
            ("IntegrationPlatforms", MenuTypes.Integration),
            ("AppConnectionPlatforms", MenuTypes.AppConnection),
            ("DeveloperAppPlatforms", MenuTypes.DeveloperApp),
            ("SocialMediaAccountPlatforms", MenuTypes.SocialMediaAccount),
            ("AccountConnectionPlatforms", MenuTypes.AccountConnection),
            ("AccountManagementPlatforms", MenuTypes.AccountManagement),
            ("AccountHubPlatforms", MenuTypes.AccountHub)
        };

        var codes = new List<string>();
        foreach (var (table, menuType) in prefixes)
        {
            await ExecuteModuleSqlAsync(db, $"""
                CREATE TABLE IF NOT EXISTS "{table}" (
                    "Id" uuid NOT NULL,
                    "Name" character varying(100) NOT NULL,
                    "Code" character varying(50) NOT NULL,
                    "Icon" character varying(500) NULL,
                    "IsActive" boolean NOT NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    "UpdatedAt" timestamp with time zone NULL,
                    CONSTRAINT "PK_{table}" PRIMARY KEY ("Id")
                );
                """);
            await ExecuteModuleSqlAsync(db, $"""
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_{table}_Code" ON "{table}" ("Code");
                """);

            foreach (var def in PlatformCatalog.All)
            {
                var id = PlatformCatalog.IdForMenu(def.Id, menuType);
                var insertSql =
                    "INSERT INTO \"" + table + "\" (\"Id\", \"Name\", \"Code\", \"Icon\", \"IsActive\", \"CreatedAt\") " +
                    "VALUES ({0}, {1}, {2}, {3}, TRUE, NOW()) " +
                    "ON CONFLICT (\"Code\") DO UPDATE SET " +
                    "\"Name\" = EXCLUDED.\"Name\", \"Icon\" = EXCLUDED.\"Icon\", \"IsActive\" = TRUE;";
                await db.Database.ExecuteSqlRawAsync(
                    insertSql,
                    id,
                    def.Name,
                    def.Code,
                    (object?)def.Icon ?? DBNull.Value);
            }

            codes.Clear();
            codes.AddRange(PlatformCatalog.All.Select(def => def.Code));
            if (codes.Count == 0)
                continue;

            var inList = string.Join(", ", codes.Select((_, index) => $"{{{index}}}"));
            await ExecuteModuleSqlAsync(
                db,
                $"""UPDATE "{table}" SET "IsActive" = FALSE WHERE "Code" NOT IN ({inList});""",
                codes.Cast<object>().ToArray());

            logger?.LogInformation("Seeded {Count} platforms into {Table}.", PlatformCatalog.All.Count, table);
        }
    }

    /// <summary>
    /// EnsureCreated does not alter existing databases — add the quoted-reply columns used by
    /// Messenger / Instagram message replies when they are missing.
    /// </summary>
    private static async Task EnsureMessageReplyColumnsAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Messages" ADD COLUMN IF NOT EXISTS "ReplyToMessageId" uuid NULL;
            """);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Messages" ADD COLUMN IF NOT EXISTS "ReplyToExternalId" character varying(200) NULL;
            """);
    }

    /// <summary>
    /// Adds MenuType to Platforms / SocialAccounts and updates the unique index on accounts.
    /// </summary>
    private static async Task EnsureMenuTypeColumnsAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Platforms" ADD COLUMN IF NOT EXISTS "MenuType" character varying(50) NOT NULL DEFAULT 'integration';
            """);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "SocialAccounts" ADD COLUMN IF NOT EXISTS "MenuType" character varying(50) NOT NULL DEFAULT 'integration';
            """);
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE "Platforms" SET "MenuType" = 'integration' WHERE "MenuType" IS NULL OR TRIM("MenuType") = '';
            """);
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE "SocialAccounts" SET "MenuType" = 'integration' WHERE "MenuType" IS NULL OR TRIM("MenuType") = '';
            """);
        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX IF EXISTS "IX_SocialAccounts_UserId_PlatformId";
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_SocialAccounts_UserId_PlatformId_MenuType"
            ON "SocialAccounts" ("UserId", "PlatformId", "MenuType");
            """);

        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX IF EXISTS "IX_Platforms_Code";
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Platforms_Code_MenuType"
            ON "Platforms" ("Code", "MenuType");
            """);
    }

    /// <summary>
    /// Adds MenuType to inbox/post entities and backfills from owning SocialAccount rows.
    /// </summary>
    private static async Task EnsureProcessDataMenuTypeColumnsAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "SocialProfiles" ADD COLUMN IF NOT EXISTS "MenuType" character varying(50) NOT NULL DEFAULT 'integration';
            """);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Posts" ADD COLUMN IF NOT EXISTS "MenuType" character varying(50) NOT NULL DEFAULT 'integration';
            """);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Comments" ADD COLUMN IF NOT EXISTS "MenuType" character varying(50) NOT NULL DEFAULT 'integration';
            """);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Conversations" ADD COLUMN IF NOT EXISTS "MenuType" character varying(50) NOT NULL DEFAULT 'integration';
            """);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Messages" ADD COLUMN IF NOT EXISTS "MenuType" character varying(50) NOT NULL DEFAULT 'integration';
            """);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "WebhookEvents" ADD COLUMN IF NOT EXISTS "MenuType" character varying(50) NULL;
            """);

        await db.Database.ExecuteSqlRawAsync("""
            UPDATE "SocialProfiles" sp
            SET "MenuType" = sa."MenuType"
            FROM "SocialAccounts" sa
            WHERE sp."SocialAccountId" = sa."Id"
              AND (sp."MenuType" IS NULL OR sp."MenuType" = 'integration');
            """);

        await db.Database.ExecuteSqlRawAsync("""
            UPDATE "Posts" p
            SET "MenuType" = sp."MenuType"
            FROM "SocialProfiles" sp
            WHERE p."SocialProfileId" = sp."Id"
              AND (p."MenuType" IS NULL OR p."MenuType" = 'integration');
            """);

        await db.Database.ExecuteSqlRawAsync("""
            UPDATE "Comments" c
            SET "MenuType" = p."MenuType"
            FROM "Posts" p
            WHERE c."PostId" = p."Id"
              AND (c."MenuType" IS NULL OR c."MenuType" = 'integration');
            """);

        await db.Database.ExecuteSqlRawAsync("""
            UPDATE "Conversations" c
            SET "MenuType" = sp."MenuType"
            FROM "SocialProfiles" sp
            WHERE c."SocialProfileId" = sp."Id"
              AND (c."MenuType" IS NULL OR c."MenuType" = 'integration');
            """);

        await db.Database.ExecuteSqlRawAsync("""
            UPDATE "Messages" m
            SET "MenuType" = c."MenuType"
            FROM "Conversations" c
            WHERE m."ConversationId" = c."Id"
              AND (m."MenuType" IS NULL OR m."MenuType" = 'integration');
            """);

        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX IF EXISTS "IX_SocialProfiles_ExternalProfileId";
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE INDEX IF NOT EXISTS "IX_SocialProfiles_ExternalProfileId_MenuType"
            ON "SocialProfiles" ("ExternalProfileId", "MenuType");
            """);

        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX IF EXISTS "IX_Comments_ExternalCommentId";
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Comments_ExternalCommentId_MenuType"
            ON "Comments" ("ExternalCommentId", "MenuType");
            """);

        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX IF EXISTS "IX_Conversations_SocialProfileId_ExternalConversationId";
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Conversations_SocialProfileId_ExternalConversationId_MenuType"
            ON "Conversations" ("SocialProfileId", "ExternalConversationId", "MenuType");
            """);

        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX IF EXISTS "IX_Messages_ExternalMessageId";
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Messages_ExternalMessageId_MenuType"
            ON "Messages" ("ExternalMessageId", "MenuType");
            """);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE INDEX IF NOT EXISTS "IX_WebhookEvents_MenuType" ON "WebhookEvents" ("MenuType");
            """);
    }

    private static async Task EnsureAppConnectionConfigsTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "AppConnectionConfigs" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "PlatformId" uuid NOT NULL,
                "PlatformCode" character varying(50) NOT NULL,
                "MenuType" character varying(50) NOT NULL DEFAULT 'app_connection',
                "Label" character varying(200) NULL,
                "ClientId" character varying(200) NOT NULL,
                "ClientSecret" text NOT NULL,
                "RedirectUri" character varying(2000) NULL,
                "WebhookUrl" character varying(2000) NULL,
                "AuthUrl" character varying(2000) NULL,
                "BaseUrl" character varying(500) NULL,
                "Scopes" character varying(2000) NULL,
                "GraphApiVersion" character varying(20) NOT NULL DEFAULT 'v21.0',
                "WebhookVerifyToken" character varying(500) NULL,
                "PhoneNumberId" character varying(100) NULL,
                "WabaId" character varying(100) NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_AppConnectionConfigs" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_AppConnectionConfigs_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_AppConnectionConfigs_Platforms_PlatformId" FOREIGN KEY ("PlatformId") REFERENCES "Platforms" ("Id") ON DELETE CASCADE
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AppConnectionConfigs_UserId_PlatformId_MenuType"
            ON "AppConnectionConfigs" ("UserId", "PlatformId", "MenuType");
            """);
    }

    private static async Task EnsureIntegrationAppConfigsTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "IntegrationAppConfigs" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "PlatformId" uuid NOT NULL,
                "PlatformCode" character varying(50) NOT NULL,
                "MenuType" character varying(50) NOT NULL DEFAULT 'integration',
                "Label" character varying(200) NULL,
                "ClientId" character varying(200) NOT NULL,
                "ClientSecret" text NOT NULL,
                "RedirectUri" character varying(2000) NULL,
                "WebhookUrl" character varying(2000) NULL,
                "AuthUrl" character varying(2000) NULL,
                "BaseUrl" character varying(500) NULL,
                "Scopes" character varying(2000) NULL,
                "GraphApiVersion" character varying(20) NOT NULL DEFAULT 'v21.0',
                "WebhookVerifyToken" character varying(500) NULL,
                "PhoneNumberId" character varying(100) NULL,
                "WabaId" character varying(100) NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_IntegrationAppConfigs" PRIMARY KEY ("Id")
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_IntegrationAppConfigs_UserId_PlatformId_MenuType"
            ON "IntegrationAppConfigs" ("UserId", "PlatformId", "MenuType");
            """);
    }

    private static async Task EnsureDeveloperAppConfigsTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "DeveloperAppConfigs" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "PlatformId" uuid NOT NULL,
                "PlatformCode" character varying(50) NOT NULL,
                "MenuType" character varying(50) NOT NULL DEFAULT 'developer_app',
                "Label" character varying(200) NULL,
                "ClientId" character varying(200) NOT NULL,
                "ClientSecret" text NOT NULL,
                "RedirectUri" character varying(2000) NULL,
                "WebhookUrl" character varying(2000) NULL,
                "AuthUrl" character varying(2000) NULL,
                "BaseUrl" character varying(500) NULL,
                "Scopes" character varying(2000) NULL,
                "GraphApiVersion" character varying(20) NOT NULL DEFAULT 'v21.0',
                "WebhookVerifyToken" character varying(500) NULL,
                "PhoneNumberId" character varying(100) NULL,
                "WabaId" character varying(100) NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_DeveloperAppConfigs" PRIMARY KEY ("Id")
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_DeveloperAppConfigs_UserId_PlatformId_MenuType"
            ON "DeveloperAppConfigs" ("UserId", "PlatformId", "MenuType");
            """);
    }
    private static async Task EnsureAccountConnectionConfigsTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "AccountConnectionConfigs" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "PlatformId" uuid NOT NULL,
                "PlatformCode" character varying(50) NOT NULL,
                "MenuType" character varying(50) NOT NULL DEFAULT 'account_connection',
                "Label" character varying(200) NULL,
                "ClientId" character varying(200) NOT NULL,
                "ClientSecret" text NOT NULL,
                "RedirectUri" character varying(2000) NULL,
                "WebhookUrl" character varying(2000) NULL,
                "AuthUrl" character varying(2000) NULL,
                "BaseUrl" character varying(500) NULL,
                "Scopes" character varying(2000) NULL,
                "GraphApiVersion" character varying(20) NOT NULL DEFAULT 'v21.0',
                "WebhookVerifyToken" character varying(500) NULL,
                "PhoneNumberId" character varying(100) NULL,
                "WabaId" character varying(100) NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_AccountConnectionConfigs" PRIMARY KEY ("Id")
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AccountConnectionConfigs_UserId_PlatformId_MenuType"
            ON "AccountConnectionConfigs" ("UserId", "PlatformId", "MenuType");
            """);
    }
    private static async Task EnsureAccountManagementConfigsTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "AccountManagementConfigs" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "PlatformId" uuid NOT NULL,
                "PlatformCode" character varying(50) NOT NULL,
                "MenuType" character varying(50) NOT NULL DEFAULT 'account_management',
                "Label" character varying(200) NULL,
                "ClientId" character varying(200) NOT NULL,
                "ClientSecret" text NOT NULL,
                "RedirectUri" character varying(2000) NULL,
                "WebhookUrl" character varying(2000) NULL,
                "AuthUrl" character varying(2000) NULL,
                "BaseUrl" character varying(500) NULL,
                "Scopes" character varying(2000) NULL,
                "GraphApiVersion" character varying(20) NOT NULL DEFAULT 'v21.0',
                "WebhookVerifyToken" character varying(500) NULL,
                "PhoneNumberId" character varying(100) NULL,
                "WabaId" character varying(100) NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_AccountManagementConfigs" PRIMARY KEY ("Id")
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AccountManagementConfigs_UserId_PlatformId_MenuType"
            ON "AccountManagementConfigs" ("UserId", "PlatformId", "MenuType");
            """);
    }
    private static async Task EnsureAccountHubConfigsTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "AccountHubConfigs" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "PlatformId" uuid NOT NULL,
                "PlatformCode" character varying(50) NOT NULL,
                "MenuType" character varying(50) NOT NULL DEFAULT 'account_hub',
                "Label" character varying(200) NULL,
                "ClientId" character varying(200) NOT NULL,
                "ClientSecret" text NOT NULL,
                "RedirectUri" character varying(2000) NULL,
                "WebhookUrl" character varying(2000) NULL,
                "AuthUrl" character varying(2000) NULL,
                "BaseUrl" character varying(500) NULL,
                "Scopes" character varying(2000) NULL,
                "GraphApiVersion" character varying(20) NOT NULL DEFAULT 'v21.0',
                "WebhookVerifyToken" character varying(500) NULL,
                "PhoneNumberId" character varying(100) NULL,
                "WabaId" character varying(100) NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_AccountHubConfigs" PRIMARY KEY ("Id")
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AccountHubConfigs_UserId_PlatformId_MenuType"
            ON "AccountHubConfigs" ("UserId", "PlatformId", "MenuType");
            """);
    }
    private static async Task EnsureSocialMediaAccountConfigsTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "SocialMediaAccountConfigs" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "PlatformId" uuid NOT NULL,
                "PlatformCode" character varying(50) NOT NULL,
                "MenuType" character varying(50) NOT NULL DEFAULT 'social_media_account',
                "Label" character varying(200) NULL,
                "ClientId" character varying(200) NOT NULL,
                "ClientSecret" text NOT NULL,
                "RedirectUri" character varying(2000) NULL,
                "WebhookUrl" character varying(2000) NULL,
                "AuthUrl" character varying(2000) NULL,
                "BaseUrl" character varying(500) NULL,
                "Scopes" character varying(2000) NULL,
                "GraphApiVersion" character varying(20) NOT NULL DEFAULT 'v21.0',
                "WebhookVerifyToken" character varying(500) NULL,
                "PhoneNumberId" character varying(100) NULL,
                "WabaId" character varying(100) NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_SocialMediaAccountConfigs" PRIMARY KEY ("Id")
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_SocialMediaAccountConfigs_UserId_PlatformId_MenuType"
            ON "SocialMediaAccountConfigs" ("UserId", "PlatformId", "MenuType");
            """);
    }

    public static async Task EnsureConfigWebhookUrlColumnsAsync(AppDbContext db)
    {
        foreach (var table in new[]
        {
            "IntegrationAppConfigs",
            "AppConnectionConfigs",
            "DeveloperAppConfigs",
            "SocialMediaAccountConfigs",
            "AccountConnectionConfigs",
            "AccountManagementConfigs",
            "AccountHubConfigs"
        })
        {
            if (!await ModuleTableMigration.TableExistsAsync(db, table))
                continue;

            await ExecuteModuleSqlAsync(db, $"""
                ALTER TABLE "{table}" ADD COLUMN IF NOT EXISTS "WebhookUrl" character varying(2000) NULL;
                """);
        }
    }

    private static async Task EnsureMessageIdLengthAsync(AppDbContext db, ILogger? logger)
    {
        foreach (var table in new[] { "IntegrationMessages", "AppConnectionMessages", "DeveloperAppMessages", "SocialMediaAccountMessages", "AccountConnectionMessages", "AccountManagementMessages", "AccountHubMessages" })
        {
            try
            {
                await ExecuteModuleSqlAsync(db, $"""
                    ALTER TABLE "{table}" ALTER COLUMN "ExternalMessageId" TYPE character varying(512);
                    """);
                await ExecuteModuleSqlAsync(db, $"""
                    ALTER TABLE "{table}" ALTER COLUMN "ReplyToExternalId" TYPE character varying(512);
                    """);
                logger?.LogInformation("Widened {Table} Instagram message ids to 512 characters.", table);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Could not widen {Table} message id columns.", table);
            }
        }
    }

    private static async Task EnsureMediaUrlLengthAsync(AppDbContext db, ILogger? logger)
    {
        foreach (var table in new[] { "IntegrationMedia", "AppConnectionMedia", "DeveloperAppMedia", "SocialMediaAccountMedia", "AccountConnectionMedia", "AccountManagementMedia", "AccountHubMedia" })
        {
            try
            {
                await ExecuteModuleSqlAsync(db, $"""
                    ALTER TABLE "{table}" ALTER COLUMN "Url" TYPE text;
                    """);
                await ExecuteModuleSqlAsync(db, $"""
                    ALTER TABLE "{table}" ALTER COLUMN "Thumbnail" TYPE text;
                    """);
                logger?.LogInformation("Widened {Table}.Url/Thumbnail to text for Instagram CDN URLs.", table);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Could not widen {Table}.Url/Thumbnail.", table);
            }
        }
    }

    private static Task ExecuteModuleSqlAsync(AppDbContext db, string sql, params object[] args)
        => args.Length == 0
            ? db.Database.ExecuteSqlRawAsync(sql)
            : db.Database.ExecuteSqlRawAsync(sql, args);
}


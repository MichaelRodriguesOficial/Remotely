using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Monitaris.Server.Converters;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models;
using System.Text.Json;

namespace Monitaris.Server.Data;

public class AppDb : IdentityDbContext
{
    private static readonly ValueComparer<string[]> _stringArrayComparer = new(
                (a, b) => (a ?? Array.Empty<string>()).SequenceEqual(b ?? Array.Empty<string>()),
                c => c.Aggregate(0, (a, b) => HashCode.Combine(a, b.GetHashCode())),
                c => c.ToArray());

    private readonly IWebHostEnvironment _hostEnv;

    public AppDb(IWebHostEnvironment hostEnvironment)
    {
        _hostEnv = hostEnvironment;
    }

    public DbSet<Alert> Alerts { get; set; }

    public DbSet<ApiToken> ApiTokens { get; set; }
    public DbSet<BrandingInfo> BrandingInfos { get; set; }
    public DbSet<DeviceGroup> DeviceGroups { get; set; }
    public DbSet<Device> Devices { get; set; }
    public DbSet<DeviceInventoryRecord> DeviceInventories { get; set; }
    public DbSet<DeviceDiagnosticRun> DeviceDiagnosticRuns { get; set; }

    public DbSet<RemoteControlSessionLog> RemoteControlSessionLogs { get; set; }
    public DbSet<InviteLink> InviteLinks { get; set; }
    public DbSet<KeyValueRecord> KeyValueRecords { get; set; }
    public DbSet<Organization> Organizations { get; set; }
    public DbSet<SavedScript> SavedScripts { get; set; }
    public DbSet<ScriptResult> ScriptResults { get; set; }
    public DbSet<ScriptRun> ScriptRuns { get; set; }
    public DbSet<ScriptSchedule> ScriptSchedules { get; set; }
    public DbSet<SharedFile> SharedFiles { get; set; }
    public DbSet<DeployPackage> DeployPackages { get; set; }
    public DbSet<DeployFile> DeployFiles { get; set; }
    public DbSet<DeployJob> DeployJobs { get; set; }
    public DbSet<DeployJobTarget> DeployJobTargets { get; set; }
    public DbSet<MonitorRule> MonitorRules { get; set; }
    public DbSet<MonitorIncident> MonitorIncidents { get; set; }
    public DbSet<MaintenanceWindow> MaintenanceWindows { get; set; }
    public DbSet<GroupPolicy> GroupPolicies { get; set; }
    public DbSet<DeviceLocation> DeviceLocations { get; set; }
    public DbSet<DeviceLostMode> DeviceLostModes { get; set; }
    public DbSet<DeviceComplianceRecord> DeviceCompliance { get; set; }
    public DbSet<BitLockerKey> BitLockerKeys { get; set; }
    public DbSet<RemoteWipeJob> RemoteWipeJobs { get; set; }
    public DbSet<ReportSchedule> ReportSchedules { get; set; }

    public DbSet<OrganizationAuditEntry> OrganizationAuditEntries { get; set; }
    public DbSet<OrganizationTag> OrganizationTags { get; set; }

    public DbSet<EmailQueueItem> EmailQueue { get; set; }
    public new DbSet<MonitarisUser> Users { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder options)
    {
        // PendingModelChangesWarning (EF Core 9+) would make Migrate() throw when a
        // provider upgrade produces cosmetic model differences.  The migrations
        // themselves are unchanged, so it's safe to ignore.
        options.ConfigureWarnings(x => x.Ignore(
            RelationalEventId.MultipleCollectionIncludeWarning,
            RelationalEventId.PendingModelChangesWarning));
        options.LogTo((message) => System.Diagnostics.Debug.Write(message));

        if (_hostEnv.IsDevelopment())
        {
            options.EnableDetailedErrors();
            options.EnableSensitiveDataLogging();
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        var jsonOptions = JsonSerializerOptions.Default;

        base.OnModelCreating(builder);

        // ASP.NET Core Identity 10 adds passkey entities (UserPasskeys DbSet).
        // Monitaris doesn't use passkeys and its migrations don't include them,
        // so they're excluded from the model (otherwise model validation fails
        // with "IdentityPasskeyData requires a primary key").
        builder.Ignore<IdentityUserPasskey<string>>();
        builder.Ignore<IdentityPasskeyData>();

        // O projeto se chamava Remotely: a tabela, o valor da coluna Discriminator e a tabela de ligação
        // com os grupos guardam o nome antigo nos bancos em uso. Mudar aqui esconderia os usuários.
        builder.Entity<IdentityUser>().ToTable("RemotelyUsers")
            .HasDiscriminator<string>("Discriminator")
            .HasValue<IdentityUser>(nameof(IdentityUser))
            .HasValue<MonitarisUser>("RemotelyUser");

        builder.Entity<Organization>()
            .HasMany(x => x.Devices)
            .WithOne(x => x.Organization);
        builder.Entity<Organization>()
            .HasMany(x => x.MonitarisUsers)
            .WithOne(x => x.Organization);
        builder.Entity<Organization>()
            .HasMany(x => x.DeviceGroups)
            .WithOne(x => x.Organization)
            .OnDelete(DeleteBehavior.ClientCascade);
        builder.Entity<Organization>()
            .HasMany(x => x.InviteLinks)
            .WithOne(x => x.Organization);
        builder.Entity<Organization>()
            .HasMany(x => x.SharedFiles)
            .WithOne(x => x.Organization)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.ClientSetNull);
        builder.Entity<Organization>()
            .HasMany(x => x.ApiTokens)
            .WithOne(x => x.Organization);
        builder.Entity<Organization>()
            .HasMany(x => x.Alerts)
            .WithOne(x => x.Organization);
        builder.Entity<Organization>()
            .HasMany(x => x.ScriptRuns)
            .WithOne(x => x.Organization)
            .OnDelete(DeleteBehavior.ClientCascade);
        builder.Entity<Organization>()
            .HasMany(x => x.ScriptSchedules)
            .WithOne(x => x.Organization)
            .OnDelete(DeleteBehavior.ClientCascade);
        builder.Entity<Organization>()
            .HasMany(x => x.ScriptResults)
            .WithOne(x => x.Organization);
        builder.Entity<Organization>()
            .HasMany(x => x.SavedScripts)
            .WithOne(x => x.Organization);
        builder.Entity<Organization>()
            .HasOne(x => x.BrandingInfo)
            .WithOne(x => x.Organization)
            .HasForeignKey<BrandingInfo>(x => x.OrganizationId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.ClientSetNull);


        builder.Entity<MonitarisUser>()
            .HasMany(x => x.DeviceGroups)
            .WithMany(x => x.Users)
            .UsingEntity("DeviceGroupRemotelyUser");

        builder.Entity<MonitarisUser>()
            .HasMany(x => x.Alerts)
            .WithOne(x => x.User)
            .OnDelete(DeleteBehavior.ClientCascade);

        builder.Entity<MonitarisUser>()
            .Property(x => x.UserOptions)
            .HasConversion(
                x => JsonSerializer.Serialize(x, jsonOptions),
                x => JsonSerializer.Deserialize<MonitarisUserOptions>(x, jsonOptions));

        builder.Entity<MonitarisUser>()
            .HasMany(x => x.SavedScripts)
            .WithOne(x => x.Creator)
            .HasForeignKey(x => x.CreatorId)
            .OnDelete(DeleteBehavior.ClientCascade);

        builder.Entity<MonitarisUser>()
            .HasMany(x => x.ScriptSchedules)
            .WithOne(x => x.Creator)
            .HasForeignKey(x => x.CreatorId)
            .OnDelete(DeleteBehavior.ClientCascade);

        builder.Entity<MonitarisUser>()
            .HasIndex(x => x.UserName);

        builder.Entity<Device>()
            .Property(x => x.Drives)
            .HasConversion(
                x => JsonSerializer.Serialize(x, jsonOptions),
                x => TryDeserializeProperty<List<Drive>>(x, jsonOptions));

        builder.Entity<Device>()
           .Property(x => x.Drives)
           .Metadata.SetValueComparer(new ValueComparer<List<Drive>>(true));

        builder.Entity<Device>()
            .HasIndex(x => x.DeviceName);

        builder.Entity<Device>()
            .HasIndex(x => x.SerialNumber);

        builder.Entity<Device>()
            .HasIndex(x => x.AssetTag);

        builder.Entity<DeviceDiagnosticRun>()
            .HasOne<Device>()
            .WithMany()
            .HasForeignKey(x => x.DeviceID)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<DeviceDiagnosticRun>()
            .HasIndex(x => x.DeviceID);

        builder.Entity<RemoteControlSessionLog>()
            .HasIndex(x => new { x.OrganizationID, x.StartedAt });

        builder.Entity<EmailQueueItem>()
            .ToTable("EmailQueue");
        builder.Entity<EmailQueueItem>()
            .HasIndex(x => x.CreatedAt);
        builder.Entity<EmailQueueItem>()
            .HasIndex(x => new { x.Status, x.NextAttemptAt });

        // Distribuição de software: sem chaves estrangeiras (histórico fica mesmo se o pacote ou o computador sumir).
        builder.Entity<DeployPackage>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<DeployFile>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<DeployJob>()
            .HasIndex(x => new { x.OrganizationID, x.Status });
        builder.Entity<DeployJobTarget>()
            .HasIndex(x => new { x.JobID, x.DeviceID })
            .IsUnique();
        builder.Entity<DeployJobTarget>()
            .HasIndex(x => x.DeviceID);

        // Monitoramento: também sem chaves estrangeiras (o histórico fica se a regra ou o computador sumir).
        builder.Entity<MonitorRule>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<MonitorIncident>()
            .HasIndex(x => new { x.OrganizationID, x.ResolvedAt });
        builder.Entity<MonitorIncident>()
            .HasIndex(x => new { x.RuleID, x.DeviceID });
        builder.Entity<MaintenanceWindow>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<GroupPolicy>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<DeviceLocation>()
            .HasIndex(x => x.DeviceID);
        builder.Entity<DeviceLostMode>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<DeviceComplianceRecord>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<BitLockerKey>()
            .HasIndex(x => x.DeviceID);
        builder.Entity<RemoteWipeJob>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<RemoteWipeJob>()
            .HasIndex(x => x.DeviceID);
        builder.Entity<ReportSchedule>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<OrganizationAuditEntry>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<OrganizationTag>()
            .HasIndex(x => x.OrganizationID);
        builder.Entity<DeployJob>()
            .HasIndex(x => x.PolicyID);

        builder.Entity<DeviceInventoryRecord>()
            .HasOne<Device>()
            .WithOne()
            .HasForeignKey<DeviceInventoryRecord>(x => x.DeviceID)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<Device>()
            .HasMany(x => x.Alerts)
            .WithOne(x => x.Device)
            .OnDelete(DeleteBehavior.ClientCascade);

        builder.Entity<Device>()
            .HasMany(x => x.ScriptRuns)
            .WithMany(x => x.Devices);

        builder.Entity<Device>()
            .HasMany(x => x.ScriptSchedules)
            .WithMany(x => x.Devices);

        builder.Entity<Device>()
            .HasMany(x => x.ScriptResults)
            .WithOne(x => x.Device)
            .OnDelete(DeleteBehavior.ClientCascade);

        builder.Entity<Device>()
            .Property(x => x.MacAddresses)
            .HasConversion(
                x => JsonSerializer.Serialize(x, jsonOptions),
                x => DeserializeStringArray(x, jsonOptions),
                valueComparer: _stringArrayComparer);

        builder.Entity<DeviceGroup>()
            .HasMany(x => x.Devices)
            .WithOne(x => x.DeviceGroup)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.ClientSetNull);

        builder.Entity<DeviceGroup>()
            .HasMany(x => x.ScriptSchedules)
            .WithMany(x => x.DeviceGroups);

        builder.Entity<ScriptRun>()
            .HasMany(x => x.Devices)
            .WithMany(x => x.ScriptRuns);

        builder.Entity<ScriptRun>()
            .HasMany(x => x.Results)
            .WithOne(x => x.ScriptRun)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.ClientSetNull);


        builder.Entity<ScriptResult>()
          .Property(x => x.ErrorOutput)
          .HasConversion(
              x => JsonSerializer.Serialize(x, jsonOptions),
              x => DeserializeStringArray(x, jsonOptions))
          .Metadata
          .SetValueComparer(_stringArrayComparer);

        builder.Entity<ScriptResult>()
          .Property(x => x.StandardOutput)
          .HasConversion(
              x => JsonSerializer.Serialize(x, jsonOptions),
              x => DeserializeStringArray(x, jsonOptions))
          .Metadata
          .SetValueComparer(_stringArrayComparer);

        builder.Entity<SavedScript>()
            .HasMany(x => x.ScriptRuns)
            .WithOne(x => x.SavedScript)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.ClientSetNull);

        builder.Entity<SavedScript>()
            .HasMany(x => x.ScriptResults)
            .WithOne(x => x.SavedScript)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.ClientSetNull);

        builder.Entity<ScriptSchedule>()
            .HasMany(x => x.ScriptRuns)
            .WithOne(x => x.Schedule)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.ClientSetNull);


        var isSqlite = Database.IsSqlite();
        var isPostgres = Database.IsNpgsql();
        
        if (isSqlite || isPostgres)
        {
            // SQLite and PostgreSQL don't support DateTimeOffset natively (or don't support
            // it correctly), so we need to use a converter.
            foreach (var entityType in builder.Model.GetEntityTypes())
            {
                if (entityType.IsKeyless)
                {
                    continue;
                }

                var properties = entityType.ClrType
                    .GetProperties()
                    .Where(p => 
                        p.PropertyType == typeof(DateTimeOffset) ||
                        p.PropertyType == typeof(DateTimeOffset?));

                foreach (var property in properties)
                {
                    if (isSqlite)
                    {
                        builder
                             .Entity(entityType.Name)
                             .Property(property.Name)
                             .HasConversion(new DateTimeOffsetToStringConverter());
                    }
                    else if (isPostgres)
                    {
                        builder
                             .Entity(entityType.Name)
                             .Property(property.Name)
                             .HasConversion(new PostgresDateTimeOffsetConverter());
                    }
                }
            }
        }

    }

    private static string[] DeserializeStringArray(string value, JsonSerializerOptions jsonOptions)
    {
        try
        {
            if (string.IsNullOrEmpty(value))
            {
                return [];
            }
            return JsonSerializer.Deserialize<string[]>(value, jsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static T TryDeserializeProperty<T>(string value, JsonSerializerOptions jsonOptions)
        where T: new()
    {
        try
        {
            if (string.IsNullOrEmpty(value))
            {
                return new();
            }
            return JsonSerializer.Deserialize<T>(value, jsonOptions) ?? new();
        }
        catch
        {
            return new();
        }
    }
}

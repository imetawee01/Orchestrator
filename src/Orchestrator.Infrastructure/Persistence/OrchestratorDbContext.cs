using Microsoft.EntityFrameworkCore;
using Orchestrator.Infrastructure.Persistence.Entities;

namespace Orchestrator.Infrastructure.Persistence;

public sealed class OrchestratorDbContext : DbContext
{
    public OrchestratorDbContext(DbContextOptions<OrchestratorDbContext> options)
        : base(options)
    {
    }

    public DbSet<TurnEntity> Turns => Set<TurnEntity>();
    public DbSet<ToolCallEntity> ToolCalls => Set<ToolCallEntity>();
    public DbSet<FeedbackEntity> Feedback => Set<FeedbackEntity>();
    public DbSet<ConfigVersionEntity> ConfigVersions => Set<ConfigVersionEntity>();
    public DbSet<AppUserEntity> Users => Set<AppUserEntity>();
    public DbSet<GroupEntity> Groups => Set<GroupEntity>();
    public DbSet<UserGroupEntity> UserGroups => Set<UserGroupEntity>();
    public DbSet<ApiKeyEntity> ApiKeys => Set<ApiKeyEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("orch");

        modelBuilder.Entity<AppUserEntity>(e =>
        {
            e.ToTable("Users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Username).HasMaxLength(100).IsRequired().IsUnicode(false);
            e.Property(x => x.PasswordHash).HasMaxLength(500).IsRequired().IsUnicode(false);
            e.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            e.Property(x => x.EmployeeId).HasMaxLength(64).IsRequired().IsUnicode(false);
            e.Property(x => x.Roles).HasMaxLength(400).IsRequired().IsUnicode(false);
            e.Property(x => x.CreatedAtUtc).HasPrecision(3);
            e.HasIndex(x => x.Username).IsUnique().HasDatabaseName("UX_Users_Username");
            e.HasIndex(x => x.EmployeeId).HasDatabaseName("IX_Users_EmployeeId");
        });

        modelBuilder.Entity<GroupEntity>(e =>
        {
            e.ToTable("Groups");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Slug).HasMaxLength(120).IsRequired().IsUnicode(false);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Roles).HasMaxLength(400).IsRequired().IsUnicode(false);
            e.Property(x => x.Features).HasMaxLength(400).IsRequired().IsUnicode(false);
            e.Property(x => x.CreatedAtUtc).HasPrecision(3);
            e.HasIndex(x => x.Slug).IsUnique().HasDatabaseName("UX_Groups_Slug");
        });

        modelBuilder.Entity<UserGroupEntity>(e =>
        {
            e.ToTable("UserGroups");
            e.HasKey(x => new { x.UserId, x.GroupId });
            e.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Group)
                .WithMany(g => g.Members)
                .HasForeignKey(x => x.GroupId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApiKeyEntity>(e =>
        {
            e.ToTable("ApiKeys");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.KeyPrefix).HasMaxLength(24).IsRequired().IsUnicode(false);
            e.Property(x => x.KeyHash).HasMaxLength(64).IsRequired().IsUnicode(false);
            e.Property(x => x.Roles).HasMaxLength(400).IsRequired().IsUnicode(false);
            e.Property(x => x.CreatedBy).HasMaxLength(200).IsRequired();
            e.Property(x => x.CreatedAtUtc).HasPrecision(3);
            e.Property(x => x.LastUsedAtUtc).HasPrecision(3);
            e.HasIndex(x => x.KeyHash).IsUnique().HasDatabaseName("UX_ApiKeys_KeyHash");
            e.HasIndex(x => x.KeyPrefix).HasDatabaseName("IX_ApiKeys_KeyPrefix");
        });

        modelBuilder.Entity<TurnEntity>(e =>
        {
            e.ToTable("Turns");
            e.HasKey(x => x.TurnId);
            e.Property(x => x.EmployeeKey).HasMaxLength(64).IsRequired().IsUnicode(false);
            e.Property(x => x.EmployeeRoles).HasMaxLength(400).IsRequired();
            e.Property(x => x.MessageMasked).IsUnicode();
            e.Property(x => x.Answer).IsUnicode();
            e.Property(x => x.Outcome).HasMaxLength(30).IsRequired().IsUnicode(false);
            e.Property(x => x.RouterModel).HasMaxLength(200);
            e.Property(x => x.CreatedAt).HasPrecision(3);
            e.HasIndex(x => new { x.SessionId, x.CreatedAt }).HasDatabaseName("IX_Turns_Session");
            e.HasIndex(x => new { x.EmployeeKey, x.CreatedAt }).HasDatabaseName("IX_Turns_Employee");
            e.HasIndex(x => new { x.Outcome, x.CreatedAt }).HasDatabaseName("IX_Turns_Outcome");
        });

        modelBuilder.Entity<ToolCallEntity>(e =>
        {
            e.ToTable("ToolCalls");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.AgentName).HasMaxLength(64).IsRequired().IsUnicode(false);
            e.Property(x => x.RequestText).IsUnicode();
            e.Property(x => x.ConfirmedActionId).HasMaxLength(100).IsUnicode(false);
            e.Property(x => x.Status).HasMaxLength(30).IsUnicode(false);
            e.Property(x => x.ActionId).HasMaxLength(100).IsUnicode(false);
            e.Property(x => x.CreatedAt).HasPrecision(3);
            e.HasIndex(x => new { x.TurnId, x.Seq }).HasDatabaseName("IX_ToolCalls_Turn");
            e.HasIndex(x => new { x.AgentName, x.CreatedAt }).HasDatabaseName("IX_ToolCalls_Agent");
            e.HasOne(x => x.Turn)
                .WithMany(t => t.ToolCalls)
                .HasForeignKey(x => x.TurnId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FeedbackEntity>(e =>
        {
            e.ToTable("Feedback");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.Property(x => x.CorrectedAnswer).IsUnicode();
            e.Property(x => x.CreatedAt).HasPrecision(3);
            e.HasOne(x => x.Turn)
                .WithMany(t => t.Feedback)
                .HasForeignKey(x => x.TurnId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ConfigVersionEntity>(e =>
        {
            e.ToTable("ConfigVersions");
            e.HasKey(x => x.Version);
            e.Property(x => x.Version).ValueGeneratedOnAdd();
            e.Property(x => x.FileName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Content).IsRequired().IsUnicode();
            e.Property(x => x.ChangedBy).HasMaxLength(200).IsRequired();
            e.Property(x => x.DiffSummary).IsUnicode();
            e.Property(x => x.ChangedAt).HasPrecision(3);
            e.HasIndex(x => new { x.FileName, x.ChangedAt }).HasDatabaseName("IX_ConfigVersions_File");
        });
    }
}

using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Data.Sqlite;

namespace Kanban.Data;

public sealed class Db(DbContextOptions<Db> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
    public DbSet<Board> Boards => Set<Board>();
    public DbSet<Sprint> Sprints => Set<Sprint>();
    public DbSet<WorkItem> Tasks => Set<WorkItem>();
    public DbSet<TaskComment> Comments => Set<TaskComment>();
    public DbSet<CreationReceipt> CreationReceipts => Set<CreationReceipt>();

    public static string ConnectionString(string path)
        => new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 10, ForeignKeys = true }.ToString();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<AppUser>().Property(user => user.Name).HasMaxLength(100).IsRequired();
        model.Entity<Project>(project =>
        {
            project.Property(x => x.Name).HasMaxLength(100).IsRequired();
            project.Property(x => x.Description).HasMaxLength(500);
            project.Property(x => x.Key).HasMaxLength(16).IsRequired();
            project.HasIndex(x => x.Name);
            project.HasIndex(x => x.Key).IsUnique();
            project.HasOne(x => x.Creator).WithMany(x => x.CreatedProjects).HasForeignKey(x => x.CreatorId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ProjectMember>(member =>
        {
            member.HasKey(x => new { x.ProjectId, x.UserId });
            member.Property(x => x.Role).HasMaxLength(10).IsRequired();
            member.HasOne(x => x.Project).WithMany(x => x.Members).HasForeignKey(x => x.ProjectId);
            member.HasOne(x => x.User).WithMany(x => x.Memberships).HasForeignKey(x => x.UserId);
        });
        model.Entity<Board>(board =>
        {
            board.Property(x => x.Name).HasMaxLength(100).IsRequired();
            board.HasOne(x => x.Project).WithMany(x => x.Boards).HasForeignKey(x => x.ProjectId);
        });
        model.Entity<Sprint>(sprint =>
        {
            sprint.Property(x => x.Name).HasMaxLength(100).IsRequired();
            sprint.Property(x => x.Goal).HasMaxLength(500);
            sprint.Property(x => x.Status).HasMaxLength(10).IsRequired();
            sprint.Property(x => x.Version).IsConcurrencyToken();
            sprint.HasOne(x => x.Board).WithMany(x => x.Sprints).HasForeignKey(x => x.BoardId);
            sprint.HasIndex(x => x.BoardId).IsUnique().HasFilter("\"Status\" = 'active'");
        });
        model.Entity<WorkItem>(task =>
        {
            task.Property(x => x.Title).HasMaxLength(120).IsRequired();
            task.Property(x => x.Description).HasMaxLength(3000);
            task.Property(x => x.Status).HasMaxLength(16).IsRequired();
            task.Property(x => x.Priority).HasMaxLength(16).IsRequired();
            task.Property(x => x.Type).HasMaxLength(16).IsRequired();
            task.Property(x => x.Key).HasMaxLength(40).IsRequired();
            task.Property(x => x.Version).IsConcurrencyToken();
            // Store UTC ticks so SQLite can sort and index chronological queries.
            task.Property(x => x.CreatedAt)
                .HasConversion(value => value.UtcTicks, ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
            task.HasIndex(x => new { x.BoardId, x.Status });
            task.HasIndex(x => x.CreatedAt);
            task.HasIndex(x => x.Key).IsUnique();
            task.HasOne(x => x.Board).WithMany(x => x.Tasks).HasForeignKey(x => x.BoardId);
            task.HasOne(x => x.Sprint).WithMany(x => x.Tasks).HasForeignKey(x => x.SprintId)
                .OnDelete(DeleteBehavior.SetNull);
            task.HasOne(x => x.Creator).WithMany(x => x.CreatedTasks).HasForeignKey(x => x.CreatorId)
                .OnDelete(DeleteBehavior.Restrict);
            task.HasOne(x => x.Assignee).WithMany(x => x.AssignedTasks).HasForeignKey(x => x.AssigneeId)
                .OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<TaskComment>(comment =>
        {
            comment.Property(x => x.Body).HasMaxLength(1200).IsRequired();
            comment.Property(x => x.CreatedAt)
                .HasConversion(value => value.UtcTicks, ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
            comment.HasOne(x => x.Task).WithMany(x => x.Comments).HasForeignKey(x => x.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
            comment.HasOne(x => x.Author).WithMany(x => x.Comments).HasForeignKey(x => x.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CreationReceipt>(receipt =>
        {
            receipt.HasKey(x => new { x.UserId, x.Scope, x.RequestId });
            receipt.Property(x => x.Scope).HasMaxLength(140);
            receipt.Property(x => x.Fingerprint).HasMaxLength(64);
        });
    }
}

public sealed class DbFactory : IDesignTimeDbContextFactory<Db>
{
    public Db CreateDbContext(string[] args)
    {
        var storage = Path.GetFullPath(Environment.GetEnvironmentVariable("StoragePath") ?? "App_Data");
        Directory.CreateDirectory(storage);
        var options = new DbContextOptionsBuilder<Db>()
            .UseSqlite(Db.ConnectionString(Path.Combine(storage, "kanban.db")))
            .Options;
        return new Db(options);
    }
}

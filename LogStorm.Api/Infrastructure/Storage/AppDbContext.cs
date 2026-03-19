using Microsoft.EntityFrameworkCore;

namespace LogStorm.Api.Infrastructure.Storage;

public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<EventEntity> Events => Set<EventEntity>();
    public DbSet<IngestionHealthEntity> IngestionHealth => Set<IngestionHealthEntity>();
    public DbSet<IngestionQuarantineEntity> IngestionQuarantine => Set<IngestionQuarantineEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<EventEntity>(entity =>
        {
            entity.ToTable("events");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.DedupeKey)
                .HasColumnName("dedupe_key")
                .IsRequired();

            entity.Property(e => e.PropsJson)
                .HasColumnType("jsonb");

            entity.HasIndex(e => e.DedupeKey)
                .IsUnique();
            entity.HasIndex(e => e.Timestamp);
            entity.HasIndex(e => e.Kind);
            entity.HasIndex(e => e.Env);
            entity.HasIndex(e => e.Service);
            entity.HasIndex(e => e.TraceId);
            entity.HasIndex(e => e.PropsJson).HasMethod("gin");
        });

        modelBuilder.Entity<IngestionHealthEntity>(entity =>
        {
            entity.ToTable("ingestion_health");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Source).IsRequired();
            entity.HasIndex(e => e.Source).IsUnique();
        });

        modelBuilder.Entity<IngestionQuarantineEntity>(entity =>
        {
            entity.ToTable("ingestion_quarantine");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Source)
                .HasColumnName("source")
                .IsRequired();

            entity.Property(e => e.Payload)
                .HasColumnName("payload")
                .IsRequired();

            entity.Property(e => e.Error)
                .HasColumnName("error")
                .IsRequired();

            entity.Property(e => e.Status)
                .HasColumnName("status")
                .HasConversion<string>()
                .IsRequired();

            entity.Property(e => e.Attempts)
                .HasColumnName("attempts")
                .IsRequired();

            entity.Property(e => e.CreatedAt)
                .HasColumnName("created_at")
                .IsRequired();

            entity.Property(e => e.LastAttemptAt)
                .HasColumnName("last_attempt_at");

            entity.HasIndex(e => new { e.Status, e.CreatedAt });
        });
    }
}

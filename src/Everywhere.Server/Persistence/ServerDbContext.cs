using Microsoft.EntityFrameworkCore;

namespace Everywhere.Server.Persistence;

public sealed class ServerDbContext(DbContextOptions<ServerDbContext> options) : DbContext(options)
{
    public DbSet<ConversationEntity> Conversations => Set<ConversationEntity>();

    public DbSet<MessageEntity> Messages => Set<MessageEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConversationEntity>(entity =>
        {
            entity.HasKey(static e => e.Id);
            entity.Property(static e => e.Id).HasMaxLength(64);
            entity.Property(static e => e.Title).HasMaxLength(256);
            entity.HasIndex(static e => e.UpdatedAtUtcTicks);
            entity.Property(static e => e.CreatedAtUtc).HasConversion(
                static v => v.UtcTicks,
                static v => new DateTimeOffset(v, TimeSpan.Zero));
            entity.Property(static e => e.UpdatedAtUtc).HasConversion(
                static v => v.UtcTicks,
                static v => new DateTimeOffset(v, TimeSpan.Zero));
        });

        modelBuilder.Entity<MessageEntity>(entity =>
        {
            entity.HasKey(static e => e.Id);
            entity.Property(static e => e.Id).HasMaxLength(64);
            entity.Property(static e => e.Role).HasMaxLength(32);
            entity.HasIndex(static e => new { e.ConversationId, e.Sequence }).IsUnique();
            entity.HasOne<ConversationEntity>()
                .WithMany()
                .HasForeignKey(static e => e.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Property(static e => e.CreatedAtUtc).HasConversion(
                static v => v.UtcTicks,
                static v => new DateTimeOffset(v, TimeSpan.Zero));
        });
    }
}

public sealed class ConversationEntity
{
    public string Id { get; set; } = "";

    public string? Title { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public long CreatedAtUtcTicks { get; set; }

    public long UpdatedAtUtcTicks { get; set; }
}

public sealed class MessageEntity
{
    public string Id { get; set; } = "";

    public string ConversationId { get; set; } = "";

    public int Sequence { get; set; }

    public string Role { get; set; } = "";

    public string Content { get; set; } = "";

    public DateTimeOffset CreatedAtUtc { get; set; }

    public long CreatedAtUtcTicks { get; set; }
}
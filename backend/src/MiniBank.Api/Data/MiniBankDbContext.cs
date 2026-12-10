using Microsoft.EntityFrameworkCore;
using MiniBank.Api.Idempotency;
using MiniBank.Api.Notifications;
using MiniBank.Api.Outbox;
using MiniBank.Domain;

namespace MiniBank.Api.Data;

public sealed class MiniBankDbContext(DbContextOptions<MiniBankDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<Transfer> Transfers => Set<Transfer>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>(b =>
        {
            b.Property(u => u.Email).HasMaxLength(254);
            b.Property(u => u.Name).HasMaxLength(100);
            b.Property(u => u.PasswordHash).HasMaxLength(200);
            b.HasIndex(u => u.Email).IsUnique();
        });

        model.Entity<Account>(b =>
        {
            b.Property(a => a.Number).HasMaxLength(10);
            b.HasIndex(a => a.Number).IsUnique();
            b.HasIndex(a => a.UserId).IsUnique(); // one account per user in v1
            b.HasOne<User>().WithMany().HasForeignKey(a => a.UserId);
            b.ToTable(t => t.HasCheckConstraint("ck_accounts_balance_non_negative", "balance_cents >= 0"));
            // PostgreSQL's system column xmin as the optimistic concurrency token (ADR 0002).
            b.Property<uint>("Version").IsRowVersion();
        });

        model.Entity<LedgerEntry>(b =>
        {
            b.Property(e => e.Type).HasConversion<string>().HasMaxLength(20);
            b.Property(e => e.Description).HasMaxLength(140);
            b.HasIndex(e => new { e.AccountId, e.CreatedAt });
            b.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId);
            b.HasIndex(e => e.TransferId);
        });

        model.Entity<Transfer>(b =>
        {
            b.Property(t => t.Description).HasMaxLength(Transfer.MaxDescriptionLength);
            b.HasOne<Account>().WithMany().HasForeignKey(t => t.FromAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Account>().WithMany().HasForeignKey(t => t.ToAccountId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint("ck_transfers_amount_positive", "amount_cents > 0"));
        });

        model.Entity<IdempotencyRecord>(b =>
        {
            b.HasKey(r => new { r.UserId, r.Key });
            b.Property(r => r.Key).HasMaxLength(IdempotencyFilter.MaxKeyLength);
            b.Property(r => r.RequestHash).HasMaxLength(64);
            // text, not jsonb: jsonb reorders keys, and a replay must be byte-identical to the first response.
            b.Property(r => r.ResponseBody).HasColumnType("text");
            b.HasOne<User>().WithMany().HasForeignKey(r => r.UserId);
        });

        model.Entity<OutboxMessage>(b =>
        {
            b.Property(m => m.Type).HasMaxLength(100);
            // Partial index: the publisher only ever scans unprocessed rows, in order.
            b.HasIndex(m => m.OccurredAt).HasFilter("processed_at IS NULL").HasDatabaseName("ix_outbox_messages_unprocessed");
        });

        model.Entity<Notification>(b =>
        {
            b.HasIndex(n => n.MessageId).IsUnique();
            b.HasIndex(n => new { n.UserId, n.CreatedAt });
            b.Property(n => n.Type).HasMaxLength(100);
            b.Property(n => n.Title).HasMaxLength(100);
            b.Property(n => n.Body).HasMaxLength(300);
            b.HasOne<User>().WithMany().HasForeignKey(n => n.UserId);
        });
    }
}

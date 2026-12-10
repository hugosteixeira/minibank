using Microsoft.EntityFrameworkCore;
using MiniBank.Domain;

namespace MiniBank.Api.Data;

public sealed class MiniBankDbContext(DbContextOptions<MiniBankDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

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
        });
    }
}

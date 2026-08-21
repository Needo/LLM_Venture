using LlmGateway.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LlmGateway.Infrastructure.Persistence;

public class GatewayDbContext : DbContext
{
    public GatewayDbContext(DbContextOptions<GatewayDbContext> options) : base(options)
    {
    }

    public DbSet<ApplicationEntity> Applications => Set<ApplicationEntity>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<ProviderConfig> Providers => Set<ProviderConfig>();
    public DbSet<ModelAlias> ModelAliases => Set<ModelAlias>();
    public DbSet<UsageRecord> UsageRecords => Set<UsageRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApplicationEntity>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.HasMany(x => x.ApiKeys)
                .WithOne(k => k.Application)
                .HasForeignKey(k => k.ApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApiKey>(e =>
        {
            e.HasIndex(x => x.KeyHash).IsUnique();
            e.HasIndex(x => x.KeyPrefix);
        });

        modelBuilder.Entity<ProviderConfig>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<ModelAlias>(e =>
        {
            e.HasIndex(x => x.Alias);
        });

        modelBuilder.Entity<UsageRecord>(e =>
        {
            e.HasIndex(x => x.RequestTimestamp);
            e.HasIndex(x => x.ApplicationId);
            e.HasIndex(x => new { x.Provider, x.Model });
        });
    }
}

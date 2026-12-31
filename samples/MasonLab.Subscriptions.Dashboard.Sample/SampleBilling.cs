using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

/// <summary>The sample app's context: only the subscription tables.</summary>
internal sealed class SampleBilling(DbContextOptions<SampleBilling> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplySubscriptionModel();
}

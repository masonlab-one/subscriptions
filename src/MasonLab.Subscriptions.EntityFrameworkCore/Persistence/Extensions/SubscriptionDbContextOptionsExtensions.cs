using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Data;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Data.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;

/// <summary>Turns on what the subscription model needs at runtime.</summary>
public static class SubscriptionDbContextOptionsExtensions
{
    /// <summary>
    /// Registers the subscription revision interceptor, and a convention that drops the portable revision token when you
    /// map your database's own concurrency token on <see cref="Subscription"/>. Call it after your provider:
    /// <c>options.UseNpgsql(connection).UseSubscriptions()</c>.
    /// </summary>
    /// <param name="optionsBuilder">Your context's options builder.</param>
    /// <returns>The same builder.</returns>
    public static DbContextOptionsBuilder UseSubscriptions(this DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        if (optionsBuilder.Options.FindExtension<SubscriptionOptionsExtension>() is null)
        {
            ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(new SubscriptionOptionsExtension());
            optionsBuilder.AddInterceptors(new SubscriptionRevisionInterceptor());
        }

        return optionsBuilder;
    }

    /// <summary>See <see cref="UseSubscriptions(DbContextOptionsBuilder)"/>.</summary>
    /// <typeparam name="TContext">Your context.</typeparam>
    /// <param name="optionsBuilder">Your context's options builder.</param>
    /// <returns>The same builder.</returns>
    public static DbContextOptionsBuilder<TContext> UseSubscriptions<TContext>(this DbContextOptionsBuilder<TContext> optionsBuilder)
        where TContext : DbContext =>
        (DbContextOptionsBuilder<TContext>)UseSubscriptions((DbContextOptionsBuilder)optionsBuilder);
}

using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Data.Conventions;

/// <summary>
/// When the app maps its own concurrency token on <see cref="Subscription"/> (in any order), the portable revision is
/// removed, so a subscription never carries two tokens.
/// </summary>
internal sealed class OwnConcurrencyTokenConvention : IModelFinalizingConvention
{
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        var subscription = modelBuilder.Metadata.FindEntityType(typeof(Subscription));
        var revision = subscription?.FindProperty(SubscriptionModelBuilderExtensions.RevisionProperty);
        if (subscription is null || revision is null)
        {
            return;
        }

        if (subscription.GetProperties().Any(p => p != revision && p.IsConcurrencyToken))
        {
            subscription.RemoveProperty(revision);
        }
    }
}

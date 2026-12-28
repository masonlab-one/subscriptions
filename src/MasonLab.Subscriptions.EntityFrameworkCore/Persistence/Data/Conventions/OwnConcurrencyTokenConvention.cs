using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Data.Conventions;

/// <summary>
/// When the app maps its own concurrency token on <see cref="Subscription"/> or <see cref="Invoice"/> (in any order), the portable revision is
/// removed, so neither carries two tokens.
/// </summary>
internal sealed class OwnConcurrencyTokenConvention : IModelFinalizingConvention
{
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        DropRevisionWhenOwnToken(modelBuilder.Metadata.FindEntityType(typeof(Subscription)));
        DropRevisionWhenOwnToken(modelBuilder.Metadata.FindEntityType(typeof(Invoice)));
    }

    private static void DropRevisionWhenOwnToken(IConventionEntityType? entity)
    {
        var revision = entity?.FindProperty(SubscriptionModelBuilderExtensions.RevisionProperty);
        if (entity is null || revision is null)
        {
            return;
        }

        if (entity.GetProperties().Any(p => p != revision && p.IsConcurrencyToken))
        {
            entity.RemoveProperty(revision);
        }
    }
}

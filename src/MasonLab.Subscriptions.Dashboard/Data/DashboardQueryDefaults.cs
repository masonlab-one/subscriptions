using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Dashboard.Data;

/// <summary>Values every dashboard query shares.</summary>
internal static class DashboardQueryDefaults
{
    /// <summary>The filter that limits rows to one subscriber; the dashboard reads across all of them.</summary>
    public static readonly string[] SubscriberFilter = [SubscriptionModelBuilderExtensions.SubscriberFilterName];

    /// <summary>States in which a subscription still has a provider serving it.</summary>
    public static readonly SubscriptionState[] Serving =
        [SubscriptionState.Trialing, SubscriptionState.Active, SubscriptionState.PastDue, SubscriptionState.Grace];
}

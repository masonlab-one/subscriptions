namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>How <c>ApplySubscriptionModel</c> names the engine's columns.</summary>
public enum ColumnNaming
{
    /// <summary>Column names follow the property names (<c>SubscriberId</c>). The default.</summary>
    AsIs = 0,

    /// <summary>Lower-case snake_case column names (<c>subscriber_id</c>), for databases that name columns that way.</summary>
    SnakeCase = 1,
}

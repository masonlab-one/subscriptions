using MasonLab.SharedKernel.Entities.Models;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps the audit and soft-delete columns every engine entity inherits from <see cref="Entity"/>.</summary>
internal static class AuditColumns
{
    /// <summary>The longest user id stored in CreatedBy, UpdatedBy and DeletedBy.</summary>
    public const int Actor = 256;

    /// <summary>Maps the inherited columns; the values are the app's to fill, usually in a save interceptor.</summary>
    public static void Map<T>(EntityTypeBuilder<T> entity)
        where T : Entity
    {
        entity.Property(e => e.CreatedBy).HasMaxLength(Actor).IsRequired();
        entity.Property(e => e.UpdatedBy).HasMaxLength(Actor);
        entity.Property(e => e.DeletedBy).HasMaxLength(Actor);
    }
}

using System.Data.Common;
using System.Threading.Tasks;

namespace POSSystem.Migrations;

/// <summary>
/// Interface for individual database migrations.
/// Each migration represents a single schema change.
/// </summary>
public interface IDbMigration
{
    /// <summary>
    /// Unique version number for this migration.
    /// Migrations are applied in ascending version order.
    /// </summary>
    int Version { get; }

    /// <summary>
    /// Human-readable description of what this migration does.
    /// Stored in __schema_version table for audit purposes.
    /// </summary>
    string Description { get; }

    /// <summary>
    /// Applies the migration to the database.
    /// Should be idempotent - safe to run multiple times.
    /// </summary>
    /// <param name="connection">Open database connection to use.</param>
    /// <returns>True if migration succeeded, false if failed.</returns>
    Task<bool> UpAsync(DbConnection connection);
}

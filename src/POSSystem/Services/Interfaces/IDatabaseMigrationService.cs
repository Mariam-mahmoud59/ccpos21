using System;
using System.Threading.Tasks;

namespace POSSystem.Services.Interfaces;

/// <summary>
/// Service for managing database schema migrations.
/// Ensures safe, versioned updates with automatic backup and rollback.
/// </summary>
public interface IDatabaseMigrationService
{
    /// <summary>
    /// Gets the current schema version from the database.
    /// Returns 0 if no migrations have been applied yet.
    /// </summary>
    Task<int> GetCurrentVersionAsync();

    /// <summary>
    /// Gets the target schema version (highest available migration).
    /// </summary>
    int GetTargetVersion();

    /// <summary>
    /// Checks if there are pending migrations to apply.
    /// </summary>
    Task<bool> HasPendingMigrationsAsync();

    /// <summary>
    /// Applies all pending migrations in order.
    /// Creates a backup before starting and restores on failure.
    /// </summary>
    /// <returns>True if all migrations applied successfully, false if failed.</returns>
    Task<bool> ApplyPendingMigrationsAsync();

    /// <summary>
    /// Creates a backup of the current database.
    /// </summary>
    /// <param name="backupPath">Full path to store the backup file.</param>
    Task<bool> BackupDatabaseAsync(string backupPath);

    /// <summary>
    /// Restores the database from a backup file.
    /// </summary>
    /// <param name="backupPath">Full path to the backup file.</param>
    Task<bool> RestoreFromBackupAsync(string backupPath);

    /// <summary>
    /// Gets the directory where backups are stored.
    /// </summary>
    string GetBackupDirectory();

    /// <summary>
    /// Cleans up old backups, keeping only the most recent N backups.
    /// </summary>
    /// <param name="keepCount">Number of backups to keep (default: 10).</param>
    Task CleanupOldBackupsAsync(int keepCount = 10);
}

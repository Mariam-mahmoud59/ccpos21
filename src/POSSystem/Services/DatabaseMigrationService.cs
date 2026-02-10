using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using POSSystem.Data;
using POSSystem.Migrations;
using POSSystem.Services.Interfaces;

namespace POSSystem.Services;

/// <summary>
/// Manages database schema migrations with automatic backup and rollback.
/// Implements a versioned migration system for safe updates.
/// </summary>
public class DatabaseMigrationService : IDatabaseMigrationService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly IAuditService? _auditService;
    private readonly List<IDbMigration> _migrations;
    private readonly string _backupDirectory;
    private readonly string _databasePath;

    public DatabaseMigrationService(
        IDbContextFactory<AppDbContext> contextFactory,
        IAuditService? auditService = null)
    {
        _contextFactory = contextFactory;
        _auditService = auditService;

        // Initialize backup directory
        _backupDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "POSSystem", "backups");

        // Get database path from context
        _databasePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "POSSystem", "posdata.db");

        // Register all migrations in order
        _migrations = DiscoverMigrations();

        Debug.WriteLine($"[Migration] Initialized with {_migrations.Count} migrations, backup dir: {_backupDirectory}");
    }

    /// <summary>
    /// Discovers and registers all available migrations.
    /// </summary>
    private List<IDbMigration> DiscoverMigrations()
    {
        // Find all types implementing IDbMigration in this assembly
        var migrationTypes = typeof(DatabaseMigrationService).Assembly
            .GetTypes()
            .Where(t => typeof(IDbMigration).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract)
            .ToList();

        var migrations = new List<IDbMigration>();
        foreach (var type in migrationTypes)
        {
            try
            {
                if (Activator.CreateInstance(type) is IDbMigration migration)
                {
                    migrations.Add(migration);
                    Debug.WriteLine($"[Migration] Discovered: v{migration.Version} - {migration.Description}");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Migration] Failed to create instance of {type.Name}: {ex.Message}");
            }
        }

        return migrations.OrderBy(m => m.Version).ToList();
    }

    /// <inheritdoc />
    public async Task<int> GetCurrentVersionAsync()
    {
        try
        {
            await EnsureVersionTableExistsAsync();

            using var context = _contextFactory.CreateDbContext();
            using var connection = context.Database.GetDbConnection();
            await connection.OpenAsync();

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT MAX(version) FROM __schema_version";
            
            var result = await command.ExecuteScalarAsync();
            return result == DBNull.Value || result == null ? 0 : Convert.ToInt32(result);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Migration] Error getting current version: {ex.Message}");
            return 0;
        }
    }

    /// <inheritdoc />
    public int GetTargetVersion()
    {
        return _migrations.Count > 0 ? _migrations.Max(m => m.Version) : 0;
    }

    /// <inheritdoc />
    public async Task<bool> HasPendingMigrationsAsync()
    {
        var current = await GetCurrentVersionAsync();
        var target = GetTargetVersion();
        return current < target;
    }

    /// <inheritdoc />
    public async Task<bool> ApplyPendingMigrationsAsync()
    {
        var currentVersion = await GetCurrentVersionAsync();
        var pendingMigrations = _migrations.Where(m => m.Version > currentVersion).OrderBy(m => m.Version).ToList();

        if (!pendingMigrations.Any())
        {
            Debug.WriteLine("[Migration] No pending migrations");
            return true;
        }

        Debug.WriteLine($"[Migration] Applying {pendingMigrations.Count} pending migrations (v{currentVersion} → v{GetTargetVersion()})");

        // Create backup before starting migrations
        Directory.CreateDirectory(_backupDirectory);
        var backupPath = Path.Combine(_backupDirectory, $"posdata_v{currentVersion}_{DateTime.Now:yyyyMMdd_HHmmss}.db");

        if (File.Exists(_databasePath))
        {
            var backupSuccess = await BackupDatabaseAsync(backupPath);
            if (!backupSuccess)
            {
                Debug.WriteLine("[Migration] CRITICAL: Failed to create backup, aborting migrations");
                return false;
            }
            Debug.WriteLine($"[Migration] Backup created: {backupPath}");
        }

        // Apply each migration
        using var context = _contextFactory.CreateDbContext();
        using var connection = context.Database.GetDbConnection();
        await connection.OpenAsync();

        foreach (var migration in pendingMigrations)
        {
            try
            {
                Debug.WriteLine($"[Migration] Applying v{migration.Version}: {migration.Description}");

                var success = await migration.UpAsync(connection);
                if (!success)
                {
                    throw new Exception($"Migration v{migration.Version} returned false");
                }

                // Record successful migration
                await RecordMigrationAsync(connection, migration);

                // Log to audit service if available
                if (_auditService != null)
                {
                    await _auditService.LogActionAsync(
                        Models.AuditAction.Updated,
                        "Database",
                        null,
                        $"Applied migration v{migration.Version}: {migration.Description}",
                        $"v{currentVersion}",
                        $"v{migration.Version}");
                }

                Debug.WriteLine($"[Migration] ✓ v{migration.Version} applied successfully");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Migration] ✗ v{migration.Version} FAILED: {ex.Message}");

                // Attempt rollback from backup
                if (File.Exists(backupPath))
                {
                    Debug.WriteLine($"[Migration] Attempting rollback from backup...");
                    await connection.CloseAsync();
                    await RestoreFromBackupAsync(backupPath);
                }

                return false;
            }
        }

        // Clean up old backups
        await CleanupOldBackupsAsync(10);

        Debug.WriteLine($"[Migration] All migrations applied successfully (now at v{GetTargetVersion()})");
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> BackupDatabaseAsync(string backupPath)
    {
        try
        {
            if (!File.Exists(_databasePath))
            {
                Debug.WriteLine("[Migration] No database file to backup");
                return true;
            }

            // Use SQLite VACUUM INTO for a consistent backup
            using var connection = new SqliteConnection($"Data Source={_databasePath}");
            await connection.OpenAsync();

            using var command = connection.CreateCommand();
            command.CommandText = $"VACUUM INTO '{backupPath}'";
            await command.ExecuteNonQueryAsync();

            Debug.WriteLine($"[Migration] Backup created: {backupPath} ({new FileInfo(backupPath).Length / 1024}KB)");
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Migration] Backup failed: {ex.Message}");

            // Fallback to file copy
            try
            {
                File.Copy(_databasePath, backupPath, overwrite: true);
                Debug.WriteLine($"[Migration] Backup created via file copy: {backupPath}");
                return true;
            }
            catch (Exception copyEx)
            {
                Debug.WriteLine($"[Migration] File copy also failed: {copyEx.Message}");
                return false;
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> RestoreFromBackupAsync(string backupPath)
    {
        try
        {
            if (!File.Exists(backupPath))
            {
                Debug.WriteLine($"[Migration] Backup file not found: {backupPath}");
                return false;
            }

            // Close any open connections by waiting briefly
            await Task.Delay(500);
            GC.Collect();
            GC.WaitForPendingFinalizers();

            File.Copy(backupPath, _databasePath, overwrite: true);
            Debug.WriteLine($"[Migration] Database restored from backup: {backupPath}");
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Migration] Restore failed: {ex.Message}");
            return false;
        }
    }

    /// <inheritdoc />
    public string GetBackupDirectory() => _backupDirectory;

    /// <inheritdoc />
    public async Task CleanupOldBackupsAsync(int keepCount = 10)
    {
        try
        {
            if (!Directory.Exists(_backupDirectory)) return;

            var backupFiles = Directory.GetFiles(_backupDirectory, "posdata_*.db")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.CreationTime)
                .Skip(keepCount)
                .ToList();

            foreach (var file in backupFiles)
            {
                try
                {
                    file.Delete();
                    Debug.WriteLine($"[Migration] Deleted old backup: {file.Name}");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Migration] Failed to delete backup {file.Name}: {ex.Message}");
                }
            }

            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Migration] Cleanup error: {ex.Message}");
        }
    }

    /// <summary>
    /// Ensures the __schema_version table exists.
    /// </summary>
    private async Task EnsureVersionTableExistsAsync()
    {
        using var context = _contextFactory.CreateDbContext();
        using var connection = context.Database.GetDbConnection();
        await connection.OpenAsync();

        using var command = connection.CreateCommand();
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS __schema_version (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                version INTEGER NOT NULL UNIQUE,
                description TEXT NOT NULL,
                applied_at TEXT NOT NULL DEFAULT (datetime('now')),
                checksum TEXT
            )";
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Records a successful migration in the version table.
    /// </summary>
    private async Task RecordMigrationAsync(DbConnection connection, IDbMigration migration)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"
            INSERT OR REPLACE INTO __schema_version (version, description, applied_at)
            VALUES (@version, @description, datetime('now'))";

        var versionParam = command.CreateParameter();
        versionParam.ParameterName = "@version";
        versionParam.Value = migration.Version;
        command.Parameters.Add(versionParam);

        var descParam = command.CreateParameter();
        descParam.ParameterName = "@description";
        descParam.Value = migration.Description;
        command.Parameters.Add(descParam);

        await command.ExecuteNonQueryAsync();
    }
}

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.Threading.Tasks;

namespace POSSystem.Migrations;

/// <summary>
/// Migration 2: Adds RBAC permission fields to StaffMembers table.
/// - CanProcessRefunds: Permission to process refunds
/// - CanManageBranches: Permission to manage branches
/// - CanAccessAllBranches: Permission to view data from all branches
/// </summary>
public class Migration002_RBACPermissions : IDbMigration
{
    public int Version => 2;
    public string Description => "Add RBAC permission fields to StaffMembers table";

    public async Task<bool> UpAsync(DbConnection connection)
    {
        try
        {
            var existingColumns = await GetExistingColumnsAsync(connection, "StaffMembers");

            // Add CanProcessRefunds column if not exists
            if (!existingColumns.Contains("CanProcessRefunds"))
            {
                await ExecuteNonQueryAsync(connection,
                    "ALTER TABLE StaffMembers ADD COLUMN CanProcessRefunds INTEGER DEFAULT 0");
                Debug.WriteLine("[Migration002] Added column: CanProcessRefunds");
            }

            // Add CanManageBranches column if not exists
            if (!existingColumns.Contains("CanManageBranches"))
            {
                await ExecuteNonQueryAsync(connection,
                    "ALTER TABLE StaffMembers ADD COLUMN CanManageBranches INTEGER DEFAULT 0");
                Debug.WriteLine("[Migration002] Added column: CanManageBranches");
            }

            // Add CanAccessAllBranches column if not exists
            if (!existingColumns.Contains("CanAccessAllBranches"))
            {
                await ExecuteNonQueryAsync(connection,
                    "ALTER TABLE StaffMembers ADD COLUMN CanAccessAllBranches INTEGER DEFAULT 0");
                Debug.WriteLine("[Migration002] Added column: CanAccessAllBranches");
            }

            // Set default permissions for Admin and Manager roles
            await ExecuteNonQueryAsync(connection, @"
                UPDATE StaffMembers 
                SET CanProcessRefunds = 1, CanManageBranches = 1, CanAccessAllBranches = 1
                WHERE Level = 2"); // Admin
            Debug.WriteLine("[Migration002] Applied Admin default permissions");

            await ExecuteNonQueryAsync(connection, @"
                UPDATE StaffMembers 
                SET CanProcessRefunds = 1, CanManageBranches = 0, CanAccessAllBranches = 0
                WHERE Level = 1"); // Manager
            Debug.WriteLine("[Migration002] Applied Manager default permissions");

            Debug.WriteLine("[Migration002] ✓ RBAC permissions migration completed");
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Migration002] ✗ Error: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Gets existing column names for a table using PRAGMA table_info.
    /// </summary>
    private async Task<HashSet<string>> GetExistingColumnsAsync(DbConnection connection, string tableName)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({tableName})";

        using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var columnName = reader.GetString(1); // Column name is at index 1
            columns.Add(columnName);
        }

        return columns;
    }

    /// <summary>
    /// Executes a non-query SQL command.
    /// </summary>
    private async Task ExecuteNonQueryAsync(DbConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

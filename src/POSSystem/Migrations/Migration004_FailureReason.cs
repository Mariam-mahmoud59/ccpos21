using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.Threading.Tasks;

namespace POSSystem.Migrations;

/// <summary>
/// Migration 4: Adds FailureReason column to Transactions table.
/// Aligns with Mariam's plan: TEXT column for recording why a transaction failed/cancelled.
/// </summary>
public class Migration004_FailureReason : IDbMigration
{
    public int Version => 4;
    public string Description => "Add FailureReason column to Transactions table";

    public async Task<bool> UpAsync(DbConnection connection)
    {
        try
        {
            var existingColumns = await GetExistingColumnsAsync(connection, "Transactions");

            if (!existingColumns.Contains("FailureReason"))
            {
                using var command = connection.CreateCommand();
                command.CommandText = "ALTER TABLE Transactions ADD COLUMN FailureReason TEXT";
                await command.ExecuteNonQueryAsync();
                Debug.WriteLine("[Migration004] Added column: FailureReason");
            }

            Debug.WriteLine("[Migration004] ✓ FailureReason migration completed");
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Migration004] ✗ Error: {ex.Message}");
            return false;
        }
    }

    private async Task<HashSet<string>> GetExistingColumnsAsync(DbConnection connection, string tableName)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({tableName})";

        using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }
}

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.Threading.Tasks;

namespace POSSystem.Migrations;

/// <summary>
/// Migration 1: Adds refund tracking fields to Transactions table.
/// - RefundedAt: Timestamp when refund was processed
/// - RefundReason: Reason for the refund
/// - RefundedByStaffId: Staff member who processed the refund
/// - RefundedByStaffName: Denormalized staff name for display
/// </summary>
public class Migration001_RefundFields : IDbMigration
{
    public int Version => 1;
    public string Description => "Add refund tracking fields to Transactions table";

    public async Task<bool> UpAsync(DbConnection connection)
    {
        try
        {
            var existingColumns = await GetExistingColumnsAsync(connection, "Transactions");

            // Add RefundedAt column if not exists
            if (!existingColumns.Contains("RefundedAt"))
            {
                await ExecuteNonQueryAsync(connection,
                    "ALTER TABLE Transactions ADD COLUMN RefundedAt TEXT");
                Debug.WriteLine("[Migration001] Added column: RefundedAt");
            }

            // Add RefundReason column if not exists
            if (!existingColumns.Contains("RefundReason"))
            {
                await ExecuteNonQueryAsync(connection,
                    "ALTER TABLE Transactions ADD COLUMN RefundReason TEXT");
                Debug.WriteLine("[Migration001] Added column: RefundReason");
            }

            // Add RefundedByStaffId column if not exists
            if (!existingColumns.Contains("RefundedByStaffId"))
            {
                await ExecuteNonQueryAsync(connection,
                    "ALTER TABLE Transactions ADD COLUMN RefundedByStaffId TEXT");
                Debug.WriteLine("[Migration001] Added column: RefundedByStaffId");
            }

            // Add RefundedByStaffName column if not exists
            if (!existingColumns.Contains("RefundedByStaffName"))
            {
                await ExecuteNonQueryAsync(connection,
                    "ALTER TABLE Transactions ADD COLUMN RefundedByStaffName TEXT");
                Debug.WriteLine("[Migration001] Added column: RefundedByStaffName");
            }

            Debug.WriteLine("[Migration001] ✓ Refund fields migration completed");
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Migration001] ✗ Error: {ex.Message}");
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

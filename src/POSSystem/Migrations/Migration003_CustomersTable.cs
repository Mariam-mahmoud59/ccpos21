using System;
using System.Data.Common;
using System.Diagnostics;
using System.Threading.Tasks;

namespace POSSystem.Migrations;

/// <summary>
/// Migration 3: Creates the Customers table for customer management.
/// - Id: Unique customer identifier
/// - Name: Customer name
/// - Phone: Customer phone number
/// - Email: Optional email address
/// - Address: Optional physical address
/// - Notes: Optional notes about the customer
/// - LoyaltyPoints: Accumulated loyalty points
/// - TotalSpent: Total amount spent by customer
/// - TransactionCount: Number of transactions
/// - TenantId: For multi-tenant support
/// - CreatedAt/UpdatedAt: Timestamps
/// </summary>
public class Migration003_CustomersTable : IDbMigration
{
    public int Version => 3;
    public string Description => "Create Customers table for customer management";

    public async Task<bool> UpAsync(DbConnection connection)
    {
        try
        {
            // Check if Customers table already exists
            if (await TableExistsAsync(connection, "Customers"))
            {
                Debug.WriteLine("[Migration003] Customers table already exists, skipping");
                return true;
            }

            // Create the Customers table
            await ExecuteNonQueryAsync(connection, @"
                CREATE TABLE Customers (
                    Id TEXT PRIMARY KEY NOT NULL,
                    Name TEXT NOT NULL,
                    Phone TEXT NOT NULL,
                    Email TEXT,
                    Address TEXT,
                    Notes TEXT,
                    LoyaltyPoints REAL DEFAULT 0,
                    TotalSpent REAL DEFAULT 0,
                    TransactionCount INTEGER DEFAULT 0,
                    TenantId TEXT,
                    CreatedAt TEXT NOT NULL,
                    UpdatedAt TEXT NOT NULL
                )");
            Debug.WriteLine("[Migration003] Created Customers table");

            // Create index on Phone for fast lookups
            await ExecuteNonQueryAsync(connection,
                "CREATE INDEX IF NOT EXISTS IX_Customers_Phone ON Customers(Phone)");
            Debug.WriteLine("[Migration003] Created index on Phone");

            // Create index on TenantId for multi-tenant queries
            await ExecuteNonQueryAsync(connection,
                "CREATE INDEX IF NOT EXISTS IX_Customers_TenantId ON Customers(TenantId)");
            Debug.WriteLine("[Migration003] Created index on TenantId");

            Debug.WriteLine("[Migration003] ✓ Customers table migration completed");
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Migration003] ✗ Error: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Checks if a table exists in the database.
    /// </summary>
    private async Task<bool> TableExistsAsync(DbConnection connection, string tableName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name FROM sqlite_master WHERE type='table' AND name='{tableName}'";
        var result = await command.ExecuteScalarAsync();
        return result != null;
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

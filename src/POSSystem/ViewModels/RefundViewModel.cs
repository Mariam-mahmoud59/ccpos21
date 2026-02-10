using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSSystem.Data.Interfaces;
using POSSystem.Models;
using POSSystem.Services;
using POSSystem.Services.Interfaces;

namespace POSSystem.ViewModels;

public partial class RefundViewModel : ObservableObject
{
    private readonly IDataService _dataService;
    private readonly IThermalReceiptService _receiptService;
    private readonly ISyncService _syncService;
    private readonly IAuditService _auditService;
    private readonly ITenantContext _tenantContext;
    private readonly ActivityEventService? _activityEventService;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private ObservableCollection<Transaction> _searchResults = new();

    [ObservableProperty]
    private Transaction? _selectedTransaction;

    [ObservableProperty]
    private bool _isProcessing;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public RefundViewModel(
        IDataService dataService,
        IThermalReceiptService receiptService,
        ISyncService syncService,
        IAuditService auditService,
        ITenantContext tenantContext,
        ActivityEventService? activityEventService = null)
    {
        _dataService = dataService;
        _receiptService = receiptService;
        _syncService = syncService;
        _auditService = auditService;
        _tenantContext = tenantContext;
        _activityEventService = activityEventService;
    }

    #region Navigation
    public event EventHandler<string>? NavigationRequested;

    [RelayCommand]
    private void BackToDashboard() => NavigationRequested?.Invoke(this, "Dashboard");
    #endregion

    /// <summary>
    /// Auto-load recent transactions when the page opens.
    /// </summary>
    public async Task InitializeAsync()
    {
        IsProcessing = true;
        StatusMessage = "Loading recent transactions...";
        try
        {
            var allTransactions = await _dataService.GetTransactionsAsync();
            var recent = allTransactions
                .OrderByDescending(t => t.CreatedAt)
                .Take(50)
                .ToList();

            SearchResults = new ObservableCollection<Transaction>(recent);
            StatusMessage = recent.Count > 0
                ? $"Showing {recent.Count} recent transaction(s). Use search to filter."
                : "No transactions found.";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Refund] Load error: {ex.Message}");
            StatusMessage = "Failed to load transactions.";
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        // If search is empty, reload all recent transactions
        if (string.IsNullOrWhiteSpace(SearchQuery))
        {
            await InitializeAsync();
            return;
        }

        IsProcessing = true;
        StatusMessage = "Searching...";
        SearchResults.Clear();

        try
        {
            var query = SearchQuery.Trim();

            // Try exact match by GUID
            if (Guid.TryParse(query, out var id))
            {
                var tx = await _dataService.GetTransactionByIdAsync(id);
                if (tx != null) SearchResults.Add(tx);
            }
            else
            {
                // Search by transaction number
                var tx = await _dataService.GetTransactionByNumberAsync(query);
                if (tx != null)
                {
                    SearchResults.Add(tx);
                }
                else
                {
                    // Fallback: search all transactions and filter by partial match
                    var all = await _dataService.GetTransactionsAsync();
                    var matches = all.Where(t =>
                        (t.TransactionNumber != null && t.TransactionNumber.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                        (t.CustomerName != null && t.CustomerName.Contains(query, StringComparison.OrdinalIgnoreCase)))
                        .OrderByDescending(t => t.CreatedAt)
                        .Take(50)
                        .ToList();
                    foreach (var m in matches) SearchResults.Add(m);
                }
            }

            StatusMessage = SearchResults.Count > 0
                ? $"Found {SearchResults.Count} transaction(s)."
                : "No transaction found.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task ProcessRefundAsync(Transaction transaction)
    {
        if (transaction == null) return;
        if (transaction.Status == TransactionStatus.Refunded)
        {
            StatusMessage = "This transaction is already refunded.";
            return;
        }

        IsProcessing = true;
        StatusMessage = "Processing refund...";

        try
        {
            // 1. Update Transaction Status
            transaction.Status = TransactionStatus.Refunded;
            transaction.RefundedAt = DateTime.UtcNow;
            transaction.RefundedByStaffId = _tenantContext.CurrentStaffId;
            transaction.RefundedByStaffName = _tenantContext.CurrentStaffName;
            transaction.RefundReason = "Customer refund request";
            await _dataService.UpdateTransactionAsync(transaction);
            
            // 2. Restore Stock
            foreach (var item in transaction.Items)
            {
                var product = await _dataService.GetProductByIdAsync(item.ProductId);
                if (product != null)
                {
                    product.RetailQuantity += item.Quantity; // Add back to retail stock
                    await _dataService.UpdateProductAsync(product);
                }
            }

            // 3. Sync Transaction Status Update (maps to Supabase TEXT status)
            var transactionSyncPayload = System.Text.Json.JsonSerializer.Serialize(new
            {
                status = MapStatusToSupabase(TransactionStatus.Refunded),
                refunded_at = transaction.RefundedAt?.ToString("o"),
                refund_reason = transaction.RefundReason,
                refunded_by_staff_id = transaction.RefundedByStaffId?.ToString(),
                refunded_by_staff_name = transaction.RefundedByStaffName
            });
            
            var transactionSync = new SyncRecord
            {
                EntityId = transaction.Id,
                EntityType = "Transaction",
                Operation = SyncOperation.Update,
                Payload = transactionSyncPayload,
                CreatedAt = DateTime.UtcNow,
                Status = SyncStatus.Pending
            };
            await _dataService.AddToSyncQueueAsync(transactionSync);

            // 4. Sync to Supabase refunds table (Mariam's plan: standalone refunds table)
            var refundId = Guid.NewGuid();
            var refundSyncPayload = System.Text.Json.JsonSerializer.Serialize(new
            {
                id = refundId.ToString(),
                business_id = _tenantContext.CurrentBusinessId?.ToString(),
                transaction_id = transaction.Id.ToString(),
                amount = transaction.Total,
                reason = transaction.RefundReason ?? "Customer refund request",
                status = "succeeded",
                requested_by = _tenantContext.CurrentStaffName ?? "Staff",
                processed_at = DateTime.UtcNow.ToString("o"),
                created_at = DateTime.UtcNow.ToString("o")
            });
            
            var refundSync = new SyncRecord
            {
                EntityId = refundId,
                EntityType = "Refund",
                Operation = SyncOperation.Create,
                Payload = refundSyncPayload,
                CreatedAt = DateTime.UtcNow,
                Status = SyncStatus.Pending
            };
            await _dataService.AddToSyncQueueAsync(refundSync);
            
            // 5. Audit Log
            await _auditService.LogActionAsync(
                AuditAction.RefundIssued,
                "Transaction",
                transaction.Id,
                $"Refund issued for {transaction.TransactionNumber}",
                "Completed",
                "Refunded"
            );

            // 6. Print Refund Receipt
            var receipt = new ReceiptModel
            {
                StoreName = "REFUND RECEIPT",
                TransactionNumber = transaction.TransactionNumber + "-R",
                BranchName = _tenantContext.CurrentBranchName,
                Timestamp = DateTime.UtcNow,
                ReceiptFooter = "Refund Issued"
            };
            receipt.Items = transaction.Items.Select(i => new ReceiptLineItem
            {
                ProductName = i.ProductName,
                Quantity = -i.Quantity,
                UnitPrice = i.UnitPrice,
            }).ToList();

            await _receiptService.PrintReceiptAsync(receipt);

            StatusMessage = "Refund processed successfully.";
            Debug.WriteLine($"[Refund] ✓ Processed refund for {transaction.TransactionNumber}, synced to refunds table");
            
            // Refresh results
            await SearchAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Refund failed: {ex.Message}";
            Debug.WriteLine($"[Refund] ✗ Error: {ex.Message}");
        }
        finally
        {
            IsProcessing = false;
        }
    }

    /// <summary>
    /// Maps C# TransactionStatus enum to Supabase TEXT status values per Mariam's plan.
    /// </summary>
    private static string MapStatusToSupabase(TransactionStatus status) => status switch
    {
        TransactionStatus.Completed => "succeeded",
        TransactionStatus.Refunded => "succeeded", // Refund status is on the refunds table
        TransactionStatus.Cancelled => "cancelled",
        TransactionStatus.Failed => "failed",
        _ => "succeeded"
    };
}


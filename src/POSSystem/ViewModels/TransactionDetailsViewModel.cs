using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSSystem.Data.Interfaces;
using POSSystem.Models;
using POSSystem.Services;
using POSSystem.Services.Interfaces;

namespace POSSystem.ViewModels;

/// <summary>
/// ViewModel for displaying detailed transaction information.
/// </summary>
public partial class TransactionDetailsViewModel : ObservableObject
{
    private readonly IDataService _dataService;
    private readonly IAuditService _auditService;
    private readonly IPermissionService _permissionService;
    private readonly ITenantContext _tenantContext;

    [ObservableProperty]
    private Transaction? _transaction;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isRefundEnabled;

    [ObservableProperty]
    private bool _isRefundDialogVisible;

    [ObservableProperty]
    private string _refundReason = string.Empty;

    [ObservableProperty]
    private bool _isProcessingRefund;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private string _successMessage = string.Empty;

    public ObservableCollection<TransactionItem> Items { get; } = new();

    /// <summary>
    /// Event raised when the dialog should close.
    /// </summary>
    public event EventHandler? CloseRequested;

    public TransactionDetailsViewModel(
        IDataService dataService,
        IAuditService auditService,
        IPermissionService permissionService,
        ITenantContext tenantContext)
    {
        _dataService = dataService;
        _auditService = auditService;
        _permissionService = permissionService;
        _tenantContext = tenantContext;
    }

    /// <summary>
    /// Loads transaction details by ID.
    /// </summary>
    public async Task LoadTransactionAsync(Guid transactionId)
    {
        IsLoading = true;
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;

        try
        {
            Transaction = await _dataService.GetTransactionByIdAsync(transactionId);
            
            Items.Clear();
            if (Transaction?.Items != null)
            {
                foreach (var item in Transaction.Items)
                {
                    Items.Add(item);
                }
            }

            // Check if refund is available
            IsRefundEnabled = Transaction?.Status == TransactionStatus.Completed 
                              && _permissionService.CanProcessRefunds();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TransactionDetails] Error loading: {ex.Message}");
            ErrorMessage = "Failed to load transaction details.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void ShowRefundDialog()
    {
        RefundReason = string.Empty;
        IsRefundDialogVisible = true;
    }

    [RelayCommand]
    private void CancelRefund()
    {
        IsRefundDialogVisible = false;
    }

    [RelayCommand]
    private async Task ProcessRefundAsync()
    {
        if (Transaction == null || string.IsNullOrWhiteSpace(RefundReason))
        {
            ErrorMessage = "Please enter a refund reason.";
            return;
        }

        IsProcessingRefund = true;
        ErrorMessage = string.Empty;

        try
        {
            var staffId = _tenantContext.CurrentStaffId ?? Guid.Empty;
            var staffName = _tenantContext.CurrentStaffName ?? "Unknown";

            var success = await _dataService.ProcessRefundAsync(
                Transaction.Id, 
                RefundReason, 
                staffId, 
                staffName);

            if (success)
            {
                // Log audit
                await _auditService.LogRefundIssuedAsync(
                    Transaction.Id, 
                    Transaction.Total, 
                    RefundReason);

                SuccessMessage = $"Refund processed successfully! E£ {Transaction.Total:N2}";
                IsRefundDialogVisible = false;
                IsRefundEnabled = false;

                // Reload to show updated status
                await LoadTransactionAsync(Transaction.Id);
            }
            else
            {
                ErrorMessage = "Failed to process refund. Please try again.";
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TransactionDetails] Refund error: {ex.Message}");
            ErrorMessage = $"Refund error: {ex.Message}";
        }
        finally
        {
            IsProcessingRefund = false;
        }
    }

    [RelayCommand]
    private void Close()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}

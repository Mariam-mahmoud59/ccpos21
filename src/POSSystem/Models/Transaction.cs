using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace POSSystem.Models;

/// <summary>
/// JSON converter that maps TransactionStatus enum to Supabase TEXT values.
/// Completed→succeeded, Failed→failed, Cancelled→cancelled, Refunded stays as enum (refund info is in refunds table)
/// </summary>
public class TransactionStatusJsonConverter : JsonConverter<TransactionStatus>
{
    public override TransactionStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return value switch
        {
            "succeeded" => TransactionStatus.Completed,
            "failed" => TransactionStatus.Failed,
            "cancelled" => TransactionStatus.Cancelled,
            _ => Enum.TryParse<TransactionStatus>(value, true, out var result) ? result : TransactionStatus.Completed
        };
    }

    public override void Write(Utf8JsonWriter writer, TransactionStatus value, JsonSerializerOptions options)
    {
        var text = value switch
        {
            TransactionStatus.Completed => "succeeded",
            TransactionStatus.Failed => "failed",
            TransactionStatus.Cancelled => "cancelled",
            TransactionStatus.Refunded => "succeeded", // Refund status lives in the refunds table
            _ => "succeeded"
        };
        writer.WriteStringValue(text);
    }
}

/// <summary>
/// Status of the transaction.
/// </summary>
[JsonConverter(typeof(TransactionStatusJsonConverter))]
public enum TransactionStatus
{
    Completed,
    Refunded,
    Cancelled,
    Failed
}

/// <summary>
/// Represents a sales transaction in the POS system.
/// </summary>
public class Transaction
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    
    [Required]
    [MaxLength(50)]
    public string TransactionNumber { get; set; } = string.Empty;
    
    public virtual ICollection<TransactionItem> Items { get; set; } = new List<TransactionItem>();
    
    public decimal SubTotal { get; set; }
    
    public decimal TaxRate { get; set; } = 0.14m; // 14% default tax
    
    public decimal TaxAmount { get; set; }
    
    public decimal Total { get; set; }
    
    [MaxLength(50)]
    public string PaymentMethod { get; set; } = "Cash";
    
    /// <summary>
    /// Status of the transaction (Completed, Refunded, Cancelled).
    /// </summary>
    public TransactionStatus Status { get; set; } = TransactionStatus.Completed;
    
    /// <summary>
    /// Reason for failure or cancellation (null for successful transactions).
    /// Syncs as TEXT to Supabase.
    /// </summary>
    [MaxLength(500)]
    public string? FailureReason { get; set; }
    
    /// <summary>
    /// Fawry reference number or card authorization code.
    /// </summary>
    [MaxLength(50)]
    public string? PaymentReference { get; set; }
    
    public Guid? CustomerId { get; set; }
    
    [MaxLength(200)]
    public string? CustomerName { get; set; }
    
    /// <summary>
    /// Customer phone number for Mobile/Card receipts.
    /// </summary>
    [MaxLength(20)]
    public string? CustomerPhone { get; set; }
    
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    
    public bool IsSynced { get; set; } = false;
    
    #region Sync Fields
    
    /// <summary>
    /// Links transaction to business profile.
    /// </summary>
    public Guid? BusinessId { get; set; }
    
    /// <summary>
    /// Links transaction to specific branch.
    /// </summary>
    public Guid? BranchId { get; set; }
    
    /// <summary>
    /// Staff member who processed this transaction.
    /// </summary>
    public Guid? StaffMemberId { get; set; }
    
    /// <summary>
    /// Tracks update source for sync conflict resolution.
    /// </summary>
    public UpdateSource LastUpdatedBy { get; set; } = UpdateSource.Desktop;
    
    #endregion

    #region Refund Fields
    
    /// <summary>
    /// When the transaction was refunded.
    /// </summary>
    public DateTime? RefundedAt { get; set; }
    
    /// <summary>
    /// Reason for the refund.
    /// </summary>
    [MaxLength(500)]
    public string? RefundReason { get; set; }
    
    /// <summary>
    /// Staff member who processed the refund.
    /// </summary>
    public Guid? RefundedByStaffId { get; set; }
    
    /// <summary>
    /// Denormalized staff name for display.
    /// </summary>
    [MaxLength(100)]
    public string? RefundedByStaffName { get; set; }
    
    #endregion
    
    /// <summary>
    /// Calculates totals based on items.
    /// </summary>
    public void CalculateTotals()
    {
        SubTotal = 0;
        foreach (var item in Items)
        {
            SubTotal += item.LineTotal;
        }
        TaxAmount = SubTotal * TaxRate;
        Total = SubTotal + TaxAmount;
    }
}

using System;
using System.ComponentModel.DataAnnotations;

namespace POSSystem.Models;

/// <summary>
/// Represents a customer in the POS system with loyalty tracking.
/// </summary>
public class Customer
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(20)]
    public string Phone { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Email { get; set; }

    [MaxLength(500)]
    public string? Address { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    /// <summary>
    /// Loyalty points accumulated by the customer.
    /// </summary>
    public decimal LoyaltyPoints { get; set; } = 0;

    /// <summary>
    /// Total amount spent by this customer.
    /// </summary>
    public decimal TotalSpent { get; set; } = 0;

    /// <summary>
    /// Number of transactions by this customer.
    /// </summary>
    public int TransactionCount { get; set; } = 0;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Tenant ID for multi-tenant support.
    /// </summary>
    public Guid? TenantId { get; set; }
}

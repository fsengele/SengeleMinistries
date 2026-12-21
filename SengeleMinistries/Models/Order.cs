using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace SengeleMinistries.Models
{
    public class Order
    {
        [Key]
        public int OrderId { get; set; }

        [Required]
        public int MemberId { get; set; }

        // ==========================================
        // CUSTOMER INFORMATION
        // ==========================================

        [Required]
        [StringLength(100)]
        public string FirstName { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string LastName { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        [StringLength(200)]
        public string Email { get; set; } = string.Empty;

        [Required]
        [StringLength(30)]
        public string Phone { get; set; } = string.Empty;

        // ==========================================
        // SHIPPING ADDRESS
        // ==========================================

        [Required]
        [StringLength(250)]
        public string Address { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string City { get; set; } = string.Empty;

        [Required]
        [StringLength(50)]
        public string State { get; set; } = string.Empty;

        [Required]
        [StringLength(20)]
        public string ZipCode { get; set; } = string.Empty;

        [Required]
        [StringLength(2)]
        public string Country { get; set; } = "US";

        // ==========================================
        // ORDER AMOUNTS
        // ==========================================

        [Precision(18, 2)]
        public decimal Subtotal { get; set; }

        [Precision(18, 2)]
        public decimal ShippingAmount { get; set; }

        [Precision(18, 2)]
        public decimal TaxAmount { get; set; }

        [Precision(18, 2)]
        public decimal Total { get; set; }

        [Required]
        [StringLength(3)]
        public string Currency { get; set; } = "USD";

        // ==========================================
        // ORDER STATUS
        // ==========================================

        [Required]
        [StringLength(50)]
        public string OrderStatus { get; set; } = "Pending";

        [Required]
        [StringLength(50)]
        public string PaymentStatus { get; set; } = "Pending";

        // ==========================================
        // STRIPE PAYMENT INFORMATION
        // ==========================================

        [StringLength(150)]
        public string? StripePaymentIntentId { get; set; }

        [StringLength(50)]
        public string? PaymentMethod { get; set; }

        public DateTime? PaidAt { get; set; }

        public bool? IsLivePayment { get; set; }

        // ==========================================
        // STRIPE TAX INFORMATION
        // ==========================================

        [StringLength(200)]
        public string? StripeTaxCalculationId { get; set; }

        [StringLength(200)]
        public string? StripeTaxTransactionId { get; set; }

        public DateTime? TaxRecordedAt { get; set; }

        // ==========================================
        // SHIPPING INFORMATION
        // ==========================================

        public bool RequiresShipping { get; set; } = true;

        [StringLength(100)]
        public string? ShippingProvider { get; set; }

        [StringLength(200)]
        public string? ShippingService { get; set; }

        [StringLength(200)]
        public string? ShippingRateId { get; set; }

        [StringLength(200)]
        public string? ShippoTransactionId { get; set; }

        public int? EstimatedDeliveryDays { get; set; }

        [Required]
        [StringLength(50)]
        public string ShippingStatus { get; set; } = "Pending";

        // ==========================================
        // SHIPPING LABEL AND TRACKING
        // ==========================================

        [StringLength(200)]
        public string? TrackingNumber { get; set; }

        [StringLength(2000)]
        public string? TrackingUrl { get; set; }

        [StringLength(2000)]
        public string? ShippingLabelUrl { get; set; }

        public DateTime? ShippedAt { get; set; }

        public DateTime? DeliveredAt { get; set; }

        // ==========================================
        // ORDER FINALIZATION
        // ==========================================

        public DateTime? StockUpdatedAt { get; set; }

        public DateTime? CartClearedAt { get; set; }

        public DateTime? ConfirmationEmailSentAt { get; set; }

        public DateTime? FinalizedAt { get; set; }

        // ==========================================
        // ORDER DATE
        // ==========================================

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        // ==========================================
        // ORDER ITEMS
        // ==========================================

        public List<OrderItem> OrderItems { get; set; } = new();
    }
}
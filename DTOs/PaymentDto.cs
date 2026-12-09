namespace Connect_Guru.DTOs
{
    public class PaymentDto
    {
        public int PaymentId { get; set; }
        public int BusinessId { get; set; }
        public int SubscriptionId { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; } = string.Empty;
        public string PaymentGateway { get; set; } = string.Empty;
        public string? OrderId { get; set; }
        public string? PaymentIdFromGateway { get; set; }
        /// <summary>Aliases of OrderId / PaymentIdFromGateway; the app reads these names.</summary>
        public string? RazorpayOrderId => OrderId;
        public string? RazorpayPaymentId => PaymentIdFromGateway;
        public string? PlanName { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime? PaidAt { get; set; }
        public DateTime CreatedAt { get; set; }

        /// <summary>Computed live from Razorpay:CommissionPercent -- Payments has no column for this, so it is never persisted.</summary>
        public decimal CommissionPercent { get; set; }
        public decimal CommissionAmount { get; set; }
        public decimal NetAmount { get; set; }
    }
}

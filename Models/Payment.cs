namespace Connect_Guru.Models
{
    public class Payment
    {
        public int PaymentId { get; set; }
        public int BusinessId { get; set; }
        public int SubscriptionId { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "INR";
        public string PaymentGateway { get; set; } = "Razorpay";
        public string? OrderId { get; set; }
        public string? PaymentIdFromGateway { get; set; }
        public string? Signature { get; set; }
        public string Status { get; set; } = "Pending";
        public DateTime? PaidAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}

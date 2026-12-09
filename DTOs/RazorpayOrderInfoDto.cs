namespace Connect_Guru.DTOs
{
    /// <summary>Everything the mobile app needs to launch Razorpay Checkout. KeySecret is never included here.</summary>
    public class RazorpayOrderInfoDto
    {
        public string OrderId { get; set; } = string.Empty;
        public string KeyId { get; set; } = string.Empty;
        public long AmountInPaise { get; set; }
        public string Currency { get; set; } = "INR";
        public string PlanName { get; set; } = string.Empty;
    }
}

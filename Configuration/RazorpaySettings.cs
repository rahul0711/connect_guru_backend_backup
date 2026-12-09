namespace Connect_Guru.Configuration
{
    /// <summary>Strongly-typed binding of the "Razorpay" appsettings section. KeySecret must never leave the backend.</summary>
    public class RazorpaySettings
    {
        public string KeyId { get; set; } = string.Empty;
        public string KeySecret { get; set; } = string.Empty;
        public decimal CommissionPercent { get; set; }
    }
}

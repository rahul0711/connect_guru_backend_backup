namespace Connect_Guru.DTOs
{
    public class SubscriptionDto
    {
        public int SubscriptionId { get; set; }
        public int BusinessId { get; set; }
        public int PlanId { get; set; }
        public string PlanName { get; set; } = string.Empty;
        public decimal PlanPrice { get; set; }
        /// <summary>Same as PlanPrice; the app reads "price".</summary>
        public decimal Price => PlanPrice;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}

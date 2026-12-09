namespace Connect_Guru.Models
{
    public class BusinessSubscription
    {
        public int SubscriptionId { get; set; }
        public int BusinessId { get; set; }
        public int PlanId { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string Status { get; set; } = "Pending";
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}

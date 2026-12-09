namespace Connect_Guru.DTOs
{
    /// <summary>"My Business Dashboard" counters.</summary>
    public class BusinessStatsDto
    {
        public int ViewsThisWeek { get; set; }
        public int ViewsThisMonth { get; set; }
        public int ViewsTotal { get; set; }
        public int InquiriesThisWeek { get; set; }
        public int InquiriesThisMonth { get; set; }
        public int NewInquiries { get; set; }
        public int DemandResponsesThisMonth { get; set; }
        public decimal AverageRating { get; set; }
        public int ReviewCount { get; set; }
        public int FollowerCount { get; set; }
        public int SavedCount { get; set; }
        public string PlanName { get; set; } = "Free";
        public bool IsPro { get; set; }
    }
}

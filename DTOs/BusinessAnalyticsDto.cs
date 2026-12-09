namespace Connect_Guru.DTOs
{
    public class BusinessAnalyticsDto
    {
        public int Days { get; set; }
        public int TotalViews { get; set; }
        public int TotalInquiries { get; set; }
        public int TotalDemandResponses { get; set; }
        public List<DailyCountDto> Daily { get; set; } = new();
    }
}

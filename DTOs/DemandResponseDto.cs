namespace Connect_Guru.DTOs
{
    public class DemandResponseDto
    {
        public int ResponseId { get; set; }
        public int DemandId { get; set; }
        public int BusinessId { get; set; }
        public string? Message { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        public DemandDto? Demand { get; set; }
        public BusinessSummaryDto? Business { get; set; }
    }
}

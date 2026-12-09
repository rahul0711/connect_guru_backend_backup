namespace Connect_Guru.Models
{
    public class DemandResponse
    {
        public int ResponseId { get; set; }
        public int DemandId { get; set; }
        public int BusinessId { get; set; }
        public string? Message { get; set; }
        public string Status { get; set; } = "Pending";
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}

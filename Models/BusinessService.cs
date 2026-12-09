namespace Connect_Guru.Models
{
    public class BusinessService
    {
        public int ServiceId { get; set; }
        public int BusinessId { get; set; }
        public string ServiceName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public decimal? Price { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}

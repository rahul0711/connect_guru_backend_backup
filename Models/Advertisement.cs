namespace Connect_Guru.Models
{
    public class Advertisement
    {
        public int AdvertisementId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string BannerImageUrl { get; set; } = string.Empty;
        public string Placement { get; set; } = "Home";
        public string? TargetUrl { get; set; }
        public int DisplayOrder { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public int CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}

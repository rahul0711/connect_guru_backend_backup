namespace Connect_Guru.DTOs
{
    public class AdvertisementDto
    {
        public int AdvertisementId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string BannerImageUrl { get; set; } = string.Empty;
        public string Placement { get; set; } = string.Empty;
        public string? TargetUrl { get; set; }
        public int DisplayOrder { get; set; }
        public bool IsActive { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}

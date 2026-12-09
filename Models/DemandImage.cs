namespace Connect_Guru.Models
{
    public class DemandImage
    {
        public int DemandImageId { get; set; }
        public int DemandId { get; set; }
        public string ImageUrl { get; set; } = string.Empty;
        public int DisplayOrder { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}

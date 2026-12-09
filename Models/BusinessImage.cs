namespace Connect_Guru.Models
{
    public class BusinessImage
    {
        public int BusinessImageId { get; set; }
        public int BusinessId { get; set; }
        public string ImageUrl { get; set; } = string.Empty;
        public int DisplayOrder { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}

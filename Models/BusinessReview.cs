namespace Connect_Guru.Models
{
    public class BusinessReview
    {
        public int ReviewId { get; set; }
        public int BusinessId { get; set; }
        public int UserId { get; set; }
        public int Rating { get; set; }
        public string? Comment { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        /// <summary>Reviewer's FullName (joined from Users).</summary>
        public string UserName { get; set; } = string.Empty;
    }
}

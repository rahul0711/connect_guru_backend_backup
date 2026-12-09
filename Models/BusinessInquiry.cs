namespace Connect_Guru.Models
{
    public class BusinessInquiry
    {
        public int InquiryId { get; set; }
        public int BusinessId { get; set; }
        public int UserId { get; set; }
        public string Message { get; set; } = string.Empty;
        public string Status { get; set; } = "New";
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        // Joined for display
        public string BusinessName { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string UserPhone { get; set; } = string.Empty;
        public string UserEmail { get; set; } = string.Empty;
        public string? UserCity { get; set; }
    }
}

namespace Connect_Guru.DTOs
{
    public class InquiryDto
    {
        public int InquiryId { get; set; }
        public int BusinessId { get; set; }
        public string BusinessName { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        /// <summary>Customer who sent the inquiry. Phone/Email are blank when ContactLocked (Free plan).</summary>
        public int UserId { get; set; }
        public string UserName { get; set; } = string.Empty;
        public string? UserCity { get; set; }
        public string? UserPhone { get; set; }
        public string? UserEmail { get; set; }
        public bool ContactLocked { get; set; }
    }
}

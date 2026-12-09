namespace Connect_Guru.DTOs
{
    /// <summary>
    /// Lightweight Business projection for embedding inside DemandResponseDto --
    /// intentionally skips the categories/services/images composition the Business module uses,
    /// since a response listing doesn't need the full profile.
    /// </summary>
    public class BusinessSummaryDto
    {
        public int BusinessId { get; set; }
        public string BusinessName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string? Description { get; set; }
    }
}

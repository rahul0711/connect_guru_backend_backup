namespace Connect_Guru.DTOs
{
    public class BusinessDto
    {
        public int BusinessId { get; set; }
        public int OwnerUserId { get; set; }
        public string BusinessName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
        public string? Pincode { get; set; }
        public decimal? Latitude { get; set; }
        public decimal? Longitude { get; set; }
        public string? Description { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? RejectionReason { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        public string? OwnerName { get; set; }
        public string? Website { get; set; }
        public string? WhatsAppNumber { get; set; }
        /// <summary>"HH:mm" (24h), e.g. "09:00".</summary>
        public string? OpeningTime { get; set; }
        /// <summary>"HH:mm" (24h), e.g. "19:00".</summary>
        public string? ClosingTime { get; set; }
        /// <summary>Comma-separated day codes, e.g. "Mon,Tue,Wed,Thu,Fri,Sat".</summary>
        public string? WorkingDays { get; set; }
        /// <summary>Null when opening hours are not set. Evaluated in India Standard Time.</summary>
        public bool? IsOpenNow { get; set; }

        public decimal AverageRating { get; set; }
        public int ReviewCount { get; set; }
        public int FollowerCount { get; set; }
        /// <summary>Whether the calling user has bookmarked / follows this business (false when anonymous).</summary>
        public bool IsSaved { get; set; }
        public bool IsFollowing { get; set; }

        public List<CategoryDto> Categories { get; set; } = new();
        public List<BusinessServiceDto> Services { get; set; } = new();
        public List<BusinessImageDto> Images { get; set; } = new();
        public List<ProductDto> Products { get; set; } = new();
    }
}

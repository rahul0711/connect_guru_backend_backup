namespace Connect_Guru.DTOs
{
    /// <summary>
    /// All fields are optional for partial profile updates (PATCH).
    /// Only non-null fields will be applied; null fields keep their existing DB value.
    /// </summary>
    public class UpdateProfileRequestDto
    {
        public string? FullName { get; set; }

        [System.ComponentModel.DataAnnotations.RegularExpression(@"^\s*$|^[^@\s]+@[^@\s]+\.[^@\s]+$", ErrorMessage = "Invalid email format.")]
        [System.ComponentModel.DataAnnotations.MaxLength(150)]
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Address { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public string? Country { get; set; }
        public string? Pincode { get; set; }
        public string? Gender { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public decimal? Latitude { get; set; }
        public decimal? Longitude { get; set; }
        public string? Role { get; set; }
    }
}

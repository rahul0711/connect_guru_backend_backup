using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    /// <summary>
    /// Minimal sign-up -- only what's needed to create the account and prove phone ownership.
    /// Everything else (address, city, etc.) is filled in later via PATCH /api/User/profile.
    /// </summary>
    public class RegisterWithOtpRequestDto
    {
        [Required(ErrorMessage = "FullName is required.")]
        [MaxLength(150)]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "MobileNumber is required.")]
        [RegularExpression(@"^[6-9]\d{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")]
        public string MobileNumber { get; set; } = string.Empty;

        [MaxLength(20)]
        public string? Gender { get; set; }

        public DateTime? DateOfBirth { get; set; }

        [EmailAddress(ErrorMessage = "Invalid email format.")]
        [MaxLength(150)]
        public string? Email { get; set; }

        [Required(ErrorMessage = "Otp is required.")]
        [StringLength(6, MinimumLength = 6, ErrorMessage = "Otp must be 6 digits.")]
        public string Otp { get; set; } = string.Empty;
    }
}

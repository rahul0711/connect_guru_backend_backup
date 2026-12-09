using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class LoginWithOtpRequestDto
    {
        [Required(ErrorMessage = "MobileNumber is required.")]
        [RegularExpression(@"^[6-9]\d{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")]
        public string MobileNumber { get; set; } = string.Empty;

        [Required(ErrorMessage = "Otp is required.")]
        [StringLength(6, MinimumLength = 6, ErrorMessage = "Otp must be 6 digits.")]
        public string Otp { get; set; } = string.Empty;
    }
}

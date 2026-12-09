using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class SendOtpRequestDto
    {
        [Required(ErrorMessage = "MobileNumber is required.")]
        [RegularExpression(@"^[6-9]\d{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")]
        public string MobileNumber { get; set; } = string.Empty;
    }
}

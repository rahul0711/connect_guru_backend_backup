using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class ForgotPasswordRequestDto
    {
        [Required(ErrorMessage = "Mobile number is required.")]
        [RegularExpression(@"^[6-9]\d{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")]
        public string MobileNumber { get; set; } = string.Empty;
    }
}

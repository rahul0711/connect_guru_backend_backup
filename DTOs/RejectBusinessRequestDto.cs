using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class RejectBusinessRequestDto
    {
        [Required(ErrorMessage = "RejectionReason is required when rejecting a business.")]
        [MaxLength(500)]
        public string RejectionReason { get; set; } = string.Empty;
    }
}

using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class VerifyPaymentRequestDto
    {
        [Required(ErrorMessage = "RazorpayOrderId is required.")]
        public string RazorpayOrderId { get; set; } = string.Empty;

        [Required(ErrorMessage = "RazorpayPaymentId is required.")]
        public string RazorpayPaymentId { get; set; } = string.Empty;

        [Required(ErrorMessage = "RazorpaySignature is required.")]
        public string RazorpaySignature { get; set; } = string.Empty;
    }
}

using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class CreateInquiryRequestDto
    {
        [Required(ErrorMessage = "Message is required.")]
        [MaxLength(2000)]
        public string Message { get; set; } = string.Empty;
    }
}

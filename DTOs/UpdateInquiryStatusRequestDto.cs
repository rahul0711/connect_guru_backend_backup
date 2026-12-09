using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class UpdateInquiryStatusRequestDto
    {
        [Required]
        [RegularExpression("^(Read|Replied|Closed)$", ErrorMessage = "Status must be Read, Replied or Closed.")]
        public string Status { get; set; } = string.Empty;
    }
}

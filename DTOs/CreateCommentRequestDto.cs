using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class CreateCommentRequestDto
    {
        [Required(ErrorMessage = "Comment is required.")]
        [MaxLength(1000)]
        public string Comment { get; set; } = string.Empty;
    }
}

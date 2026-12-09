using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class CreateReviewRequestDto
    {
        [Range(1, 5, ErrorMessage = "Rating must be between 1 and 5.")]
        public int Rating { get; set; }

        [MaxLength(2000)]
        public string? Comment { get; set; }
    }
}

using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class CreateAdvertisementRequestDto
    {
        [Required(ErrorMessage = "Title is required.")]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        /// <summary>Home | Business | Sidebar</summary>
        [Required]
        [RegularExpression("^(Home|Business|Sidebar)$", ErrorMessage = "Placement must be Home, Business or Sidebar.")]
        public string Placement { get; set; } = "Home";

        [MaxLength(500)]
        public string? TargetUrl { get; set; }

        public int DisplayOrder { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }

        [Required(ErrorMessage = "Banner image is required.")]
        public IFormFile? Image { get; set; }
    }
}

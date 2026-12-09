using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class CreateCategoryRequestDto
    {
        [Required(ErrorMessage = "CategoryName is required.")]
        [MaxLength(150)]
        public string CategoryName { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Description { get; set; }

        public IFormFile? Image { get; set; }
    }
}

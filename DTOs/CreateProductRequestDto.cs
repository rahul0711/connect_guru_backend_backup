using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class CreateProductRequestDto
    {
        [Required(ErrorMessage = "ProductName is required.")]
        [MaxLength(200)]
        public string ProductName { get; set; } = string.Empty;

        public string? Description { get; set; }

        [Range(typeof(decimal), "0", "99999999", ErrorMessage = "Price cannot be negative.")]
        public decimal? Price { get; set; }

        public IFormFile? Image { get; set; }
    }
}

using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    /// <summary>All fields optional (PATCH). A new Image replaces the old one; RemoveImage=true clears it.</summary>
    public class UpdateProductRequestDto
    {
        [MaxLength(200)]
        public string? ProductName { get; set; }

        public string? Description { get; set; }

        [Range(typeof(decimal), "0", "99999999", ErrorMessage = "Price cannot be negative.")]
        public decimal? Price { get; set; }

        public bool? IsActive { get; set; }

        public IFormFile? Image { get; set; }

        public bool RemoveImage { get; set; }
    }
}

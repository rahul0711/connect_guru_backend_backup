using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class UpdateCategoryStatusRequestDto
    {
        [Required(ErrorMessage = "IsActive is required.")]
        public bool IsActive { get; set; }
    }
}

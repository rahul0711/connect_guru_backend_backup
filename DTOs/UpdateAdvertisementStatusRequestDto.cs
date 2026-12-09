using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class UpdateAdvertisementStatusRequestDto
    {
        [Required]
        public bool IsActive { get; set; }
    }
}

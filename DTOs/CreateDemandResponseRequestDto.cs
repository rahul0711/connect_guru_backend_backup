using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class CreateDemandResponseRequestDto
    {
        [Required(ErrorMessage = "DemandId is required.")]
        public int DemandId { get; set; }

        public string? Message { get; set; }
    }
}

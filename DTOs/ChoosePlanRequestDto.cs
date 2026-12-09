using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class ChoosePlanRequestDto
    {
        [Required(ErrorMessage = "PlanId is required.")]
        public int PlanId { get; set; }
    }
}

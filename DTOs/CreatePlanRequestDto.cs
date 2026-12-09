using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class CreatePlanRequestDto
    {
        [Required(ErrorMessage = "PlanName is required.")]
        [MaxLength(100)]
        public string PlanName { get; set; } = string.Empty;

        [Range(0, double.MaxValue, ErrorMessage = "Price cannot be negative.")]
        public decimal Price { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "DurationInDays must be greater than zero.")]
        public int DurationInDays { get; set; }

        public string? Description { get; set; }
    }
}

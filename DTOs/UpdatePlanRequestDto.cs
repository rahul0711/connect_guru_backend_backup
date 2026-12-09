using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    /// <summary>All fields optional for partial updates. IsActive is managed separately via /status.</summary>
    public class UpdatePlanRequestDto
    {
        [MaxLength(100)]
        public string? PlanName { get; set; }

        [Range(0, double.MaxValue, ErrorMessage = "Price cannot be negative.")]
        public decimal? Price { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "DurationInDays must be greater than zero.")]
        public int? DurationInDays { get; set; }

        public string? Description { get; set; }
    }
}

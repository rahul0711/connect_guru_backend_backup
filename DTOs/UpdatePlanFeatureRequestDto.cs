using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    /// <summary>PlanId is intentionally not editable here -- a feature can never be moved to a different plan.</summary>
    public class UpdatePlanFeatureRequestDto
    {
        [Required(ErrorMessage = "FeatureName is required.")]
        [MaxLength(150)]
        public string FeatureName { get; set; } = string.Empty;

        [MaxLength(255)]
        public string? FeatureValue { get; set; }
    }
}

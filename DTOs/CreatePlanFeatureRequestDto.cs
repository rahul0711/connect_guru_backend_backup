using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    public class CreatePlanFeatureRequestDto
    {
        [Required(ErrorMessage = "FeatureName is required.")]
        [MaxLength(150)]
        public string FeatureName { get; set; } = string.Empty;

        [MaxLength(255)]
        public string? FeatureValue { get; set; }
    }
}

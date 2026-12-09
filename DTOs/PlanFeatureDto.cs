namespace Connect_Guru.DTOs
{
    public class PlanFeatureDto
    {
        public int PlanFeatureId { get; set; }
        public int PlanId { get; set; }
        public string FeatureName { get; set; } = string.Empty;
        public string? FeatureValue { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}

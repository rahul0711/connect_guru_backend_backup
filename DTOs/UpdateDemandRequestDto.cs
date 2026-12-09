using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    /// <summary>
    /// All fields are optional for partial updates. Only non-null fields are applied.
    /// DemandId, UserId, and Status are intentionally absent -- they can never be changed here.
    /// </summary>
    public class UpdateDemandRequestDto
    {
        public int? CategoryId { get; set; }

        [MaxLength(200)]
        public string? Title { get; set; }

        public string? Description { get; set; }

        [Range(typeof(decimal), "0", "9999999999", ErrorMessage = "Budget cannot be negative.")]
        public decimal? Budget { get; set; }

        /// <summary>True removes the budget ("open budget"). Budget = null alone keeps the current value.</summary>
        public bool ClearBudget { get; set; }

        [MaxLength(500)]
        public string? Address { get; set; }

        [MaxLength(100)]
        public string? City { get; set; }

        [MaxLength(100)]
        public string? State { get; set; }

        [MaxLength(100)]
        public string? Country { get; set; }

        [MaxLength(20)]
        public string? Pincode { get; set; }

        [Range(typeof(decimal), "-90", "90", ErrorMessage = "Latitude must be between -90 and 90.")]
        public decimal? Latitude { get; set; }

        [Range(typeof(decimal), "-180", "180", ErrorMessage = "Longitude must be between -180 and 180.")]
        public decimal? Longitude { get; set; }
    }
}

using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    /// <summary>All fields optional (PATCH). A new Image replaces the banner.</summary>
    public class UpdateAdvertisementRequestDto
    {
        [MaxLength(200)]
        public string? Title { get; set; }

        [RegularExpression("^(Home|Business|Sidebar)$", ErrorMessage = "Placement must be Home, Business or Sidebar.")]
        public string? Placement { get; set; }

        [MaxLength(500)]
        public string? TargetUrl { get; set; }

        public int? DisplayOrder { get; set; }
        public bool? IsActive { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        /// <summary>Set true to remove the schedule (StartDate/EndDate become empty).</summary>
        public bool ClearSchedule { get; set; }

        public IFormFile? Image { get; set; }
    }
}

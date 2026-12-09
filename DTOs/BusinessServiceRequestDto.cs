using System.ComponentModel.DataAnnotations;

namespace Connect_Guru.DTOs
{
    /// <summary>
    /// Used for both create and update. On create, ServiceId is ignored (always inserted new).
    /// On update, ServiceId identifies an existing service to update; omitted/unknown ServiceId is inserted as new.
    /// </summary>
    public class BusinessServiceRequestDto
    {
        public int? ServiceId { get; set; }

        [Required(ErrorMessage = "ServiceName is required.")]
        [MaxLength(200)]
        public string ServiceName { get; set; } = string.Empty;

        public string? Description { get; set; }

        [Range(typeof(decimal), "0", "99999999", ErrorMessage = "Price cannot be negative.")]
        public decimal? Price { get; set; }
    }
}

using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;

namespace Connect_Guru.Services
{
    /// <summary>
    /// Builds BusinessDto objects the same way everywhere (public list, detail, saved, following, admin),
    /// loading ratings / followers / owner names / the caller's saved+following flags in bulk.
    /// </summary>
    public class BusinessDtoComposer
    {
        private static readonly string[] DayCodes = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
        private static readonly TimeZoneInfo IndiaTimeZone = ResolveIndiaTimeZone();

        private readonly BusinessRepository _businessRepository;
        private readonly ReviewRepository _reviewRepository;
        private readonly EngagementRepository _engagementRepository;
        private readonly ProductRepository _productRepository;

        public BusinessDtoComposer(
            BusinessRepository businessRepository,
            ReviewRepository reviewRepository,
            EngagementRepository engagementRepository,
            ProductRepository productRepository)
        {
            _businessRepository   = businessRepository;
            _reviewRepository     = reviewRepository;
            _engagementRepository = engagementRepository;
            _productRepository    = productRepository;
        }

        /// <param name="currentUserId">Caller (null when anonymous) — drives IsSaved / IsFollowing.</param>
        /// <param name="includeProducts">Products are only needed on the detail screen.</param>
        /// <param name="activeProductsOnly">Owners see inactive products too.</param>
        public async Task<List<BusinessDto>> ComposeManyAsync(
            List<Business> businesses, int? currentUserId, bool includeProducts = false, bool activeProductsOnly = true)
        {
            var ids = businesses.Select(b => b.BusinessId).ToList();

            var ratings    = await _reviewRepository.GetSummariesAsync(ids);
            var followers  = await _engagementRepository.GetFollowerCountsAsync(ids);
            var ownerNames = await _businessRepository.GetUserNamesAsync(businesses.Select(b => b.OwnerUserId));

            HashSet<int> saved = new(), following = new();
            if (currentUserId.HasValue)
            {
                saved     = (await _engagementRepository.GetSavedBusinessIdsAsync(currentUserId.Value)).ToHashSet();
                following = (await _engagementRepository.GetFollowedBusinessIdsAsync(currentUserId.Value)).ToHashSet();
            }

            var result = new List<BusinessDto>(businesses.Count);
            foreach (var b in businesses)
            {
                var dto = MapToDto(b);

                var categories = await _businessRepository.GetCategoriesForBusinessAsync(b.BusinessId);
                var services   = await _businessRepository.GetServicesForBusinessAsync(b.BusinessId);
                var images     = await _businessRepository.GetImagesForBusinessAsync(b.BusinessId);

                dto.Categories = categories.Select(MapCategory).ToList();
                dto.Services = services.Select(s => new BusinessServiceDto
                {
                    ServiceId   = s.ServiceId,
                    ServiceName = s.ServiceName,
                    Description = s.Description,
                    Price       = s.Price,
                    IsActive    = s.IsActive
                }).ToList();
                dto.Images = images.Select(i => new BusinessImageDto
                {
                    BusinessImageId = i.BusinessImageId,
                    ImageUrl        = i.ImageUrl,
                    DisplayOrder    = i.DisplayOrder
                }).ToList();

                if (includeProducts)
                    dto.Products = (await _productRepository.GetForBusinessAsync(b.BusinessId, activeProductsOnly))
                        .Select(MapProduct).ToList();

                if (ratings.TryGetValue(b.BusinessId, out var rating))
                {
                    dto.AverageRating = rating.Average;
                    dto.ReviewCount   = rating.Count;
                }
                dto.FollowerCount = followers.GetValueOrDefault(b.BusinessId);
                dto.OwnerName     = ownerNames.GetValueOrDefault(b.OwnerUserId);
                dto.IsSaved       = saved.Contains(b.BusinessId);
                dto.IsFollowing   = following.Contains(b.BusinessId);

                result.Add(dto);
            }
            return result;
        }

        public async Task<BusinessDto> ComposeOneAsync(Business business, int? currentUserId, bool includeProducts = true, bool activeProductsOnly = true)
            => (await ComposeManyAsync(new List<Business> { business }, currentUserId, includeProducts, activeProductsOnly))[0];

        public static BusinessDto MapToDto(Business b) => new()
        {
            BusinessId      = b.BusinessId,
            OwnerUserId     = b.OwnerUserId,
            BusinessName    = b.BusinessName,
            Email           = b.Email,
            PhoneNumber     = b.PhoneNumber,
            Address         = b.Address,
            City            = b.City,
            State           = b.State,
            Country         = b.Country,
            Pincode         = b.Pincode,
            Latitude        = b.Latitude,
            Longitude       = b.Longitude,
            Description     = b.Description,
            Website         = b.Website,
            WhatsAppNumber  = b.WhatsAppNumber,
            OpeningTime     = b.OpeningTime?.ToString(@"hh\:mm"),
            ClosingTime     = b.ClosingTime?.ToString(@"hh\:mm"),
            WorkingDays     = b.WorkingDays,
            IsOpenNow       = ComputeIsOpenNow(b),
            Status          = b.Status,
            RejectionReason = b.RejectionReason,
            ApprovedAt      = b.ApprovedAt,
            CreatedAt       = b.CreatedAt,
            UpdatedAt       = b.UpdatedAt
        };

        public static CategoryDto MapCategory(Category c) => new()
        {
            CategoryId   = c.CategoryId,
            CategoryName = c.CategoryName,
            Description  = c.Description,
            ImageUrl     = c.ImageUrl,
            IsActive     = c.IsActive,
            CreatedAt    = c.CreatedAt,
            UpdatedAt    = c.UpdatedAt
        };

        public static ProductDto MapProduct(BusinessProduct p) => new()
        {
            ProductId   = p.ProductId,
            BusinessId  = p.BusinessId,
            ProductName = p.ProductName,
            Description = p.Description,
            Price       = p.Price,
            ImageUrl    = p.ImageUrl,
            IsActive    = p.IsActive,
            CreatedAt   = p.CreatedAt,
            UpdatedAt   = p.UpdatedAt
        };

        /// <summary>
        /// Open if today (India time) is a working day and the current time is between opening and closing.
        /// Supports overnight hours (e.g. 18:00–02:00). Null when hours are not configured.
        /// </summary>
        public static bool? ComputeIsOpenNow(Business b, DateTime? utcNow = null)
        {
            if (b.OpeningTime == null || b.ClosingTime == null) return null;
            var local = TimeZoneInfo.ConvertTimeFromUtc(utcNow ?? DateTime.UtcNow, IndiaTimeZone);
            var now = local.TimeOfDay;
            var open = b.OpeningTime.Value;
            var close = b.ClosingTime.Value;

            bool IsWorkingDay(DayOfWeek day)
            {
                if (string.IsNullOrWhiteSpace(b.WorkingDays)) return true; // hours set but no days = every day
                return b.WorkingDays.Split(',', StringSplitOptions.TrimEntries).Contains(DayCodes[(int)day]);
            }

            if (open == close) return IsWorkingDay(local.DayOfWeek); // 24h on working days
            if (open < close)
                return IsWorkingDay(local.DayOfWeek) && now >= open && now < close;

            // Overnight: open late today, or still open from yesterday's shift.
            if (now >= open) return IsWorkingDay(local.DayOfWeek);
            if (now < close) return IsWorkingDay(local.AddDays(-1).DayOfWeek);
            return false;
        }

        private static TimeZoneInfo ResolveIndiaTimeZone()
        {
            foreach (var id in new[] { "Asia/Kolkata", "India Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* try next */ }
            }
            return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
        }
    }
}

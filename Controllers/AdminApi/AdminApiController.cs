using System.ComponentModel.DataAnnotations;
using Connect_Guru.Controllers.Loyalty;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Connect_Guru.Services.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers.AdminApi
{
    /// <summary>
    /// JSON version of the admin web dashboard (/admin) for the mobile admin app.
    /// Same data and the same business rules as the web pages — it calls the very same repository / service methods.
    /// Auth: JWT from POST /api/Auth/login of a user whose role is "Admin".
    /// Every response uses the usual { success, message, data } envelope.
    /// </summary>
    [Route("api/admin")]
    [Authorize(Roles = "Admin")]
    public partial class AdminApiController : LoyaltyApiControllerBase
    {
        private static readonly string[] BusinessStatuses = { "Pending", "Approved", "Rejected", "Suspended" };
        private static readonly string[] DemandStatuses = { "Open", "Closed", "Cancelled" };

        private readonly AdminDashboardRepository _repo;
        private readonly UserRepository _users;
        private readonly BusinessRepository _businesses;
        private readonly ILogger<AdminApiController> _logger;

        public AdminApiController(AdminDashboardRepository repo, UserRepository users, BusinessRepository businesses, ILogger<AdminApiController> logger)
        {
            _repo = repo; _users = users; _businesses = businesses; _logger = logger;
        }

        private T Svc<T>() where T : notnull => HttpContext.RequestServices.GetRequiredService<T>();
        private static int Pg(int page) => Math.Max(1, page);
        private static int Size(int pageSize) => Math.Clamp(pageSize, 1, 100);
        private IActionResult Done(string message) => Ok(DTOs.ApiResponseDto.Ok(message));

        /// <summary>Loyalty extras are optional: they fail only if migration 004 was not run.</summary>
        private async Task<T?> TryLoyalty<T>(Func<Task<T>> load, string what) where T : class
        {
            try { return await load(); }
            catch (Exception ex) { _logger.LogWarning(ex, "Loyalty data unavailable ({What}).", what); return null; }
        }

        // ═══════════════════════ dashboard ═══════════════════════

        /// <summary>Overview page: totals, 30-day chart, revenue, recent items + badge counts for the menu.</summary>
        [HttpGet("dashboard")]
        public async Task<IActionResult> Dashboard()
        {
            var overview = await _repo.GetOverviewAsync();
            var pending = await _repo.PendingBusinessCountAsync();
            var badges = await TryLoyalty(() => Svc<LoyaltyAdminService>().NavCountsAsync(), "nav counts");
            return OkData(new { overview, pendingCompanies = pending, loyaltyBadges = badges });
        }

        /// <summary>Live activity feed. kind = one of AdminDashboardRepository.ActivityKinds, or empty for everything.</summary>
        [HttpGet("activity")]
        public async Task<IActionResult> Activity([FromQuery] string? kind, [FromQuery] int page = 1, [FromQuery] int pageSize = 40)
        {
            if (!string.IsNullOrEmpty(kind) && !AdminDashboardRepository.ActivityKinds.Contains(kind)) kind = null;
            var size = Size(pageSize);
            var items = await _repo.GetActivityAsync(kind, Pg(page), size);
            return OkData(new { kinds = AdminDashboardRepository.ActivityKinds, kind, page = Pg(page), hasMore = items.Count == size, items });
        }

        /// <summary>Global search across customers, companies and requirements.</summary>
        [HttpGet("search")]
        public async Task<IActionResult> Search([FromQuery] string? q) => OkData(await _repo.SearchAsync(q ?? ""));

        // ═══════════════════════ customers (all users) ═══════════════════════

        [HttpGet("customers")]
        public async Task<IActionResult> Customers([FromQuery] string? q, [FromQuery] string? role, [FromQuery] string? status,
            [FromQuery] string sort = "newest", [FromQuery] int page = 1, [FromQuery] int pageSize = 24)
        {
            var result = await _repo.GetUsersAsync(q, role, status, sort, Pg(page), Size(pageSize));
            return OkData(new { result, roleCounts = await _repo.GetRoleCountsAsync() });
        }

        [HttpGet("customers/{id:int}")]
        public async Task<IActionResult> Customer(int id)
        {
            var detail = await _repo.GetUserDetailAsync(id);
            if (detail == null) return NotFound(DTOs.ApiResponseDto.Fail("Customer not found."));
            var loyalty = await TryLoyalty(() => Svc<LoyaltyAdminService>().CustomerLoyaltyAsync(id), "customer");
            return OkData(new { detail, loyalty });
        }

        public class StatusBody { [Required] public string Status { get; set; } = ""; }

        [HttpPatch("customers/{id:int}/status")]
        public async Task<IActionResult> CustomerStatus(int id, [FromBody] StatusBody body)
        {
            if (body.Status != "Active" && body.Status != "Inactive")
                return BadRequest(DTOs.ApiResponseDto.Fail("Status must be Active or Inactive."));
            if (id == UserId && body.Status != "Active")
                return BadRequest(DTOs.ApiResponseDto.Fail("You can't deactivate your own account."));
            if (await _repo.SetUserStatusAsync(id, body.Status) == 0)
                return NotFound(DTOs.ApiResponseDto.Fail("Customer not found."));
            return Done(body.Status == "Active" ? "Account activated — the user can log in again." : "Account deactivated — the user can no longer log in.");
        }

        public class PasswordBody { [Required] public string NewPassword { get; set; } = ""; }

        [HttpPatch("customers/{id:int}/password")]
        public async Task<IActionResult> CustomerPassword(int id, [FromBody] PasswordBody body)
        {
            var pwd = body.NewPassword?.Trim() ?? "";
            if (pwd.Length < 6) return BadRequest(DTOs.ApiResponseDto.Fail("Password must be at least 6 characters."));
            if (await _users.GetUserByIdAsync(id) == null) return NotFound(DTOs.ApiResponseDto.Fail("Customer not found."));
            await _users.UpdatePasswordHashAsync(id, PasswordHelper.ToStored(pwd));
            return Done("Password updated. The user can log in with the new password now.");
        }

        // ═══════════════════════ companies (approve / reject / suspend stay at /api/Businesses/admin/{id}/…) ═══════════════════════

        [HttpGet("companies")]
        public async Task<IActionResult> Companies([FromQuery] string? q, [FromQuery] string? status, [FromQuery] int? categoryId,
            [FromQuery] string? plan, [FromQuery] string sort = "newest", [FromQuery] int page = 1, [FromQuery] int pageSize = 24)
        {
            if (!string.IsNullOrEmpty(status) && !BusinessStatuses.Contains(status)) status = null;
            var result = await _repo.GetBusinessesAsync(q, status, categoryId, plan, sort, Pg(page), Size(pageSize));
            return OkData(new
            {
                result,
                statusCounts = await _repo.GetBusinessStatusCountsAsync(),
                categories = await _repo.GetCategoryOptionsAsync(),
            });
        }

        [HttpGet("companies/{id:int}")]
        public async Task<IActionResult> Company(int id)
        {
            var detail = await _repo.GetBusinessDetailAsync(id, _businesses);
            if (detail == null) return NotFound(DTOs.ApiResponseDto.Fail("Company not found."));
            var loyalty = await TryLoyalty(() => Svc<LoyaltyAdminService>().BusinessLoyaltyAsync(id), "company");
            return OkData(new { detail, loyalty = loyalty == null ? null : MerchantView(loyalty) });
        }

        // ═══════════════════════ requirements (demands) ═══════════════════════

        [HttpGet("requirements")]
        public async Task<IActionResult> Requirements([FromQuery] string? q, [FromQuery] string? status, [FromQuery] int? categoryId,
            [FromQuery] string sort = "newest", [FromQuery] int page = 1, [FromQuery] int pageSize = 24)
        {
            if (!string.IsNullOrEmpty(status) && !DemandStatuses.Contains(status)) status = null;
            var result = await _repo.GetDemandsAsync(q, status, categoryId, sort, Pg(page), Size(pageSize));
            return OkData(new
            {
                result,
                statusCounts = await _repo.GetDemandStatusCountsAsync(),
                categories = await _repo.GetCategoryOptionsAsync(),
            });
        }

        [HttpGet("requirements/{id:int}")]
        public async Task<IActionResult> Requirement(int id)
        {
            var detail = await _repo.GetDemandDetailAsync(id);
            return detail == null ? NotFound(DTOs.ApiResponseDto.Fail("Requirement not found.")) : OkData(detail);
        }

        [HttpPatch("requirements/{id:int}/status")]
        public async Task<IActionResult> RequirementStatus(int id, [FromBody] StatusBody body)
        {
            if (!DemandStatuses.Contains(body.Status))
                return BadRequest(DTOs.ApiResponseDto.Fail("Status must be Open, Closed or Cancelled."));
            if (await _repo.SetDemandStatusAsync(id, body.Status) == 0)
                return NotFound(DTOs.ApiResponseDto.Fail("Requirement not found."));
            return Done($"Requirement marked as {body.Status}.");
        }

        /// <summary>Hides a comment on a requirement (it disappears from the app).</summary>
        [HttpDelete("comments/{id:int}")]
        public async Task<IActionResult> HideComment(int id) =>
            await _repo.HideCommentAsync(id) > 0 ? Done("Comment removed from the app.") : NotFound(DTOs.ApiResponseDto.Fail("Comment not found."));

        // ═══════════════════════ responses / inquiries / reviews ═══════════════════════

        [HttpGet("responses")]
        public async Task<IActionResult> Responses([FromQuery] string? q, [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 24)
        {
            var result = await _repo.GetResponsesAsync(q, status, Pg(page), Size(pageSize));
            return OkData(new { result, statusCounts = await _repo.GetResponseStatusCountsAsync() });
        }

        [HttpGet("inquiries")]
        public async Task<IActionResult> Inquiries([FromQuery] string? q, [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 24)
        {
            var (result, counts, available) = await _repo.GetInquiriesAsync(q, status, Pg(page), Size(pageSize));
            return OkData(new { result, statusCounts = counts, available });
        }

        [HttpGet("reviews")]
        public async Task<IActionResult> Reviews([FromQuery] string? q, [FromQuery] int? rating, [FromQuery] int page = 1, [FromQuery] int pageSize = 24)
        {
            var (result, breakdown, available) = await _repo.GetReviewsAsync(q, rating, Pg(page), Size(pageSize));
            return OkData(new { result, ratingBreakdown = breakdown, available });
        }

        [HttpDelete("reviews/{id:int}")]
        public async Task<IActionResult> DeleteReview(int id) =>
            await _repo.DeleteReviewAsync(id) > 0 ? Done("Review deleted.") : NotFound(DTOs.ApiResponseDto.Fail("Review not found."));

        // ═══════════════════════ payments / categories summary ═══════════════════════

        /// <summary>Payments page: totals + payments list + subscriptions (the plain list stays at GET /api/admin/payments).</summary>
        [HttpGet("payments/overview")]
        public async Task<IActionResult> PaymentsOverview([FromQuery] string? q, [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 24) =>
            OkData(await _repo.GetPaymentsAsync(q, status, Pg(page), Size(pageSize)));

        /// <summary>Categories with how many companies / requirements use each (create / edit / delete stay at /api/Categories).</summary>
        [HttpGet("categories/stats")]
        public async Task<IActionResult> CategoryStats() => OkData(await _repo.GetCategoriesAsync());

        /// <summary>Every plan (hidden ones too) with its features and how many companies are on it
        /// (create / edit / delete / features stay at /api/Plans).</summary>
        [HttpGet("plans")]
        public async Task<IActionResult> Plans()
        {
            var planRepo = Svc<PlanRepository>();
            var plans = await planRepo.GetAllPlansAsync(onlyActive: false);
            var subs = await _repo.GetActiveSubscriberCountsAsync();
            var rows = new List<object>();
            foreach (var p in plans.OrderByDescending(p => p.IsActive).ThenBy(p => p.Price))
            {
                subs.TryGetValue(p.PlanId, out var s);
                rows.Add(new
                {
                    plan = p,
                    features = await planRepo.GetFeaturesForPlanAsync(p.PlanId),
                    activeSubscribers = s.Active,
                    totalSubscribers = s.Total,
                });
            }
            return OkData(rows);
        }
    }
}

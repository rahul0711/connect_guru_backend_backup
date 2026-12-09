using System.Security.Claims;
using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Models.AdminPanel;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Connect_Guru.Controllers.AdminPanel
{
    /// <summary>
    /// Admin web dashboard at /admin (Razor views, cookie login, Admin role only).
    /// Separate from the mobile JSON API, which keeps using JWT.
    /// </summary>
    [Route("admin")]
    [Authorize(AuthenticationSchemes = AdminAuth.Scheme, Roles = "Admin")]
    [AutoValidateAntiforgeryToken]
    public partial class AdminPanelController : Controller
    {
        private const int PageSize = 24;
        private static readonly string[] BusinessStatuses = { "Pending", "Approved", "Rejected", "Suspended" };
        private static readonly string[] DemandStatuses = { "Open", "Closed", "Cancelled" };

        private readonly AdminDashboardRepository _repo;
        private readonly UserRepository _users;
        private readonly BusinessRepository _businesses;
        private readonly CategoryRepository _categories;
        private readonly AdvertisementRepository _ads;
        private readonly PlanRepository _plans;
        private readonly NotificationService _notifications;
        private readonly ImageStorageService _images;
        private readonly IMemoryCache _cache;
        private readonly ILogger<AdminPanelController> _logger;

        public AdminPanelController(AdminDashboardRepository repo, UserRepository users, BusinessRepository businesses,
            CategoryRepository categories, AdvertisementRepository ads, PlanRepository plans, NotificationService notifications,
            ImageStorageService images, IMemoryCache cache, ILogger<AdminPanelController> logger)
        {
            _repo = repo; _users = users; _businesses = businesses; _categories = categories; _ads = ads; _plans = plans;
            _notifications = notifications; _images = images; _cache = cache; _logger = logger;
        }

        private int AdminId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
        private static int P(int page) => page < 1 ? 1 : page;

        private void Flash(string message, string tone = "ok") { TempData["flash"] = message; TempData["flashTone"] = tone; }

        private IActionResult Back(string fallback)
        {
            var referer = Request.Headers.Referer.ToString();
            if (!string.IsNullOrEmpty(referer) && Uri.TryCreate(referer, UriKind.Absolute, out var u)
                && u.Host == Request.Host.Host && u.AbsolutePath.StartsWith("/admin"))
                return Redirect(u.PathAndQuery);
            return Redirect(fallback);
        }

        public override async Task OnActionExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context,
            Microsoft.AspNetCore.Mvc.Filters.ActionExecutionDelegate next)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                try { ViewBag.PendingCount = await _repo.PendingBusinessCountAsync(); }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not load pending count."); ViewBag.PendingCount = 0; }
                try { ViewBag.LoyaltyNav = await HttpContext.RequestServices.GetRequiredService<Services.Loyalty.LoyaltyAdminService>().NavCountsAsync(); }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not load loyalty badge counts (has migration 004 been run?)."); }
            }
            await next();
        }

        // ── login / logout ──────────────────────────────────────────────────────

        [HttpGet("login")]
        [AllowAnonymous]
        public IActionResult Login(string? returnUrl)
        {
            if (User.Identity?.IsAuthenticated == true && User.IsInRole("Admin")) return Redirect("/admin");
            ViewBag.ReturnUrl = returnUrl;
            return View();
        }

        [HttpPost("login")]
        [AllowAnonymous]
        public async Task<IActionResult> Login(string identifier, string password, string? returnUrl)
        {
            ViewBag.ReturnUrl = returnUrl;
            ViewBag.Identifier = identifier;
            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "?";
            var key = "admin-login-fail:" + ip;
            var fails = _cache.TryGetValue<int>(key, out var f) ? f : 0;
            if (fails >= 8)
            {
                ViewBag.Error = "Too many failed attempts. Please wait 15 minutes and try again.";
                return View();
            }

            if (string.IsNullOrWhiteSpace(identifier) || string.IsNullOrEmpty(password))
            {
                ViewBag.Error = "Enter your email or phone number and password.";
                return View();
            }

            try
            {
                var user = await _users.GetUserByEmailOrPhoneAsync(identifier.Trim().ToLowerInvariant());
                var ok = user != null && PasswordHelper.Verify(password, user.PasswordHash);
                var role = ok ? await _users.GetUserRoleAsync(user!.UserId) : "";

                if (!ok || !string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase))
                {
                    _cache.Set(key, fails + 1, TimeSpan.FromMinutes(15));
                    ViewBag.Error = ok ? "This account is not an admin account." : "Wrong email/phone or password.";
                    return View();
                }
                if (!string.Equals(user!.Status, "Active", StringComparison.OrdinalIgnoreCase))
                {
                    ViewBag.Error = "This admin account is not active.";
                    return View();
                }

                if (PasswordHelper.IsLegacyHash(user.PasswordHash))
                    await _users.UpdatePasswordHashAsync(user.UserId, PasswordHelper.ToStored(password));

                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
                    new(ClaimTypes.Name, string.IsNullOrWhiteSpace(user.FullName) ? "Admin" : user.FullName),
                    new(ClaimTypes.Email, user.Email ?? ""),
                    new(ClaimTypes.Role, "Admin"),
                };
                await HttpContext.SignInAsync(AdminAuth.Scheme,
                    new ClaimsPrincipal(new ClaimsIdentity(claims, AdminAuth.Scheme)),
                    new AuthenticationProperties { IsPersistent = true });
                _cache.Remove(key);
                _logger.LogInformation("Admin dashboard login: UserId={UserId}", user.UserId);

                return Url.IsLocalUrl(returnUrl) && returnUrl!.StartsWith("/admin") ? Redirect(returnUrl) : Redirect("/admin");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Admin login failed.");
                var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
                ViewBag.Error = env.IsDevelopment()
                    ? $"Could not sign in — {ex.GetType().Name}: {ex.Message}"   // local runs: show the real reason
                    : "Could not sign in right now (database error). Please try again.";
                return View();
            }
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(AdminAuth.Scheme);
            return Redirect("/admin/login");
        }

        // ── overview ────────────────────────────────────────────────────────────

        [HttpGet("")]
        public async Task<IActionResult> Index() => View(await _repo.GetOverviewAsync());

        [HttpGet("activity")]
        public async Task<IActionResult> Activity(string? kind, int page = 1)
        {
            if (!string.IsNullOrEmpty(kind) && !AdminDashboardRepository.ActivityKinds.Contains(kind)) kind = null;
            ViewBag.Kind = kind;
            ViewBag.Page = P(page);
            var items = await _repo.GetActivityAsync(kind, P(page), 40);
            ViewBag.HasMore = items.Count == 40;
            return View(items);
        }

        [HttpGet("search")]
        public async Task<IActionResult> Search(string? q) => View(await _repo.SearchAsync(q ?? ""));

        // ── customers (all users) ───────────────────────────────────────────────

        [HttpGet("customers")]
        public async Task<IActionResult> Customers(string? q, string? role, string? status, string sort = "newest", int page = 1)
        {
            ViewBag.Q = q; ViewBag.Role = role; ViewBag.Status = status; ViewBag.Sort = sort;
            ViewBag.RoleCounts = await _repo.GetRoleCountsAsync();
            return View(await _repo.GetUsersAsync(q, role, status, sort, P(page), PageSize));
        }

        [HttpGet("customers/{id:int}")]
        public async Task<IActionResult> Customer(int id)
        {
            var vm = await _repo.GetUserDetailAsync(id);
            if (vm == null) return NotFoundPage("Customer not found");
            try { ViewBag.Loyalty = await Svc<Services.Loyalty.LoyaltyAdminService>().CustomerLoyaltyAsync(id); }
            catch (Exception ex) { _logger.LogWarning(ex, "Loyalty data unavailable for user {Id}.", id); }
            return View(vm);
        }

        [HttpPost("customers/{id:int}/status")]
        public async Task<IActionResult> CustomerStatus(int id, string status)
        {
            if (status != "Active" && status != "Inactive") return BadRequest();
            if (id == AdminId && status != "Active") { Flash("You can't deactivate your own account.", "error"); return Back($"/admin/customers/{id}"); }
            try
            {
                await _repo.SetUserStatusAsync(id, status);
                Flash(status == "Active" ? "Account activated — the user can log in again." : "Account deactivated — the user can no longer log in.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not set status for user {Id}.", id);
                Flash($"Could not change the status: {ex.Message}", "error");
            }
            return Back($"/admin/customers/{id}");
        }

        [HttpPost("customers/{id:int}/password")]
        public async Task<IActionResult> CustomerPassword(int id, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Trim().Length < 6)
            {
                Flash("Password must be at least 6 characters.", "error");
                return Back($"/admin/customers/{id}");
            }
            await _users.UpdatePasswordHashAsync(id, PasswordHelper.ToStored(newPassword.Trim()));
            Flash("Password updated. The user can log in with the new password now.");
            return Back($"/admin/customers/{id}");
        }

        // ── companies ───────────────────────────────────────────────────────────

        [HttpGet("companies")]
        public async Task<IActionResult> Companies(string? q, string? status, int? category, string? plan, string sort = "newest", string view = "grid", int page = 1)
        {
            if (!string.IsNullOrEmpty(status) && !BusinessStatuses.Contains(status)) status = null;
            ViewBag.Q = q; ViewBag.Status = status; ViewBag.Category = category; ViewBag.Plan = plan; ViewBag.Sort = sort;
            ViewBag.View = view == "table" ? "table" : "grid";
            ViewBag.StatusCounts = await _repo.GetBusinessStatusCountsAsync();
            ViewBag.Categories = await _repo.GetCategoryOptionsAsync();
            return View(await _repo.GetBusinessesAsync(q, status, category, plan, sort, P(page), PageSize));
        }

        [HttpGet("companies/{id:int}")]
        public async Task<IActionResult> Company(int id)
        {
            var vm = await _repo.GetBusinessDetailAsync(id, _businesses);
            if (vm == null) return NotFoundPage("Company not found");
            try { ViewBag.Loyalty = await Svc<Services.Loyalty.LoyaltyAdminService>().BusinessLoyaltyAsync(id); }
            catch (Exception ex) { _logger.LogWarning(ex, "Loyalty data unavailable for business {Id}.", id); }
            return View(vm);
        }

        [HttpPost("companies/{id:int}/approve")]
        public Task<IActionResult> Approve(int id) => ChangeBusinessStatus(id, "Approved", null);

        [HttpPost("companies/{id:int}/reject")]
        public Task<IActionResult> Reject(int id, string? reason) =>
            ChangeBusinessStatus(id, "Rejected", string.IsNullOrWhiteSpace(reason) ? "Not approved by admin" : reason.Trim());

        [HttpPost("companies/{id:int}/suspend")]
        public Task<IActionResult> Suspend(int id) => ChangeBusinessStatus(id, "Suspended", "Suspended by Admin");

        private async Task<IActionResult> ChangeBusinessStatus(int id, string status, string? reason)
        {
            var business = await _businesses.GetBusinessByIdAsync(id);
            if (business == null) return NotFoundPage("Company not found");

            await _businesses.UpdateBusinessStatusAsync(id, status, AdminId, reason);
            // Same in-app notifications as the mobile admin API (best-effort, never throws).
            switch (status)
            {
                case "Approved":
                    await _notifications.NotifyAsync(business.OwnerUserId, "Business approved 🎉",
                        $"\"{business.BusinessName}\" is now live on Connect Guru.",
                        NotificationService.Types.BusinessApproved, "Business", business.BusinessId);
                    Flash($"“{business.BusinessName}” approved — it is now live in the app.");
                    break;
                case "Rejected":
                    await _notifications.NotifyAsync(business.OwnerUserId, "Business not approved",
                        $"\"{business.BusinessName}\" was not approved: {reason}",
                        NotificationService.Types.BusinessRejected, "Business", business.BusinessId);
                    Flash($"“{business.BusinessName}” rejected. The owner was notified.");
                    break;
                case "Suspended":
                    await _notifications.NotifyAsync(business.OwnerUserId, "Business suspended",
                        $"\"{business.BusinessName}\" has been suspended. Please contact support.",
                        NotificationService.Types.BusinessSuspended, "Business", business.BusinessId);
                    Flash($"“{business.BusinessName}” suspended — hidden from the app.");
                    break;
            }
            return Back($"/admin/companies/{id}");
        }

        // ── requirements (demands) ──────────────────────────────────────────────

        [HttpGet("requirements")]
        public async Task<IActionResult> Requirements(string? q, string? status, int? category, string sort = "newest", string view = "grid", int page = 1)
        {
            if (!string.IsNullOrEmpty(status) && !DemandStatuses.Contains(status)) status = null;
            ViewBag.Q = q; ViewBag.Status = status; ViewBag.Category = category; ViewBag.Sort = sort;
            ViewBag.View = view == "table" ? "table" : "grid";
            ViewBag.StatusCounts = await _repo.GetDemandStatusCountsAsync();
            ViewBag.Categories = await _repo.GetCategoryOptionsAsync();
            return View(await _repo.GetDemandsAsync(q, status, category, sort, P(page), PageSize));
        }

        [HttpGet("requirements/{id:int}")]
        public async Task<IActionResult> Requirement(int id)
        {
            var vm = await _repo.GetDemandDetailAsync(id);
            return vm == null ? NotFoundPage("Requirement not found") : View(vm);
        }

        [HttpPost("requirements/{id:int}/status")]
        public async Task<IActionResult> RequirementStatus(int id, string status)
        {
            if (!DemandStatuses.Contains(status)) return BadRequest();
            await _repo.SetDemandStatusAsync(id, status);
            Flash($"Requirement marked as {status}.");
            return Back($"/admin/requirements/{id}");
        }

        [HttpPost("comments/{id:int}/hide")]
        public async Task<IActionResult> HideComment(int id)
        {
            var n = await _repo.HideCommentAsync(id);
            Flash(n > 0 ? "Comment removed from the app." : "Comment not found.", n > 0 ? "ok" : "error");
            return Back("/admin/requirements");
        }

        // ── responses / inquiries / reviews ─────────────────────────────────────

        [HttpGet("responses")]
        public async Task<IActionResult> Responses(string? q, string? status, int page = 1)
        {
            ViewBag.Q = q; ViewBag.Status = status;
            ViewBag.StatusCounts = await _repo.GetResponseStatusCountsAsync();
            return View(await _repo.GetResponsesAsync(q, status, P(page), PageSize));
        }

        [HttpGet("inquiries")]
        public async Task<IActionResult> Inquiries(string? q, string? status, int page = 1)
        {
            ViewBag.Q = q; ViewBag.Status = status;
            var (result, counts, available) = await _repo.GetInquiriesAsync(q, status, P(page), PageSize);
            ViewBag.StatusCounts = counts; ViewBag.Available = available;
            return View(result);
        }

        [HttpGet("reviews")]
        public async Task<IActionResult> Reviews(string? q, int? rating, int page = 1)
        {
            ViewBag.Q = q; ViewBag.Rating = rating;
            var (result, breakdown, available) = await _repo.GetReviewsAsync(q, rating, P(page), PageSize);
            ViewBag.Breakdown = breakdown; ViewBag.Available = available;
            return View(result);
        }

        [HttpPost("reviews/{id:int}/delete")]
        public async Task<IActionResult> DeleteReview(int id)
        {
            var n = await _repo.DeleteReviewAsync(id);
            Flash(n > 0 ? "Review deleted." : "Review not found.", n > 0 ? "ok" : "error");
            return Back("/admin/reviews");
        }

        // ── payments ────────────────────────────────────────────────────────────

        [HttpGet("payments")]
        public async Task<IActionResult> Payments(string? q, string? status, int page = 1)
        {
            ViewBag.Q = q; ViewBag.Status = status;
            return View(await _repo.GetPaymentsAsync(q, status, P(page), PageSize));
        }

        // ── categories / ads ────────────────────────────────────────────────────

        [HttpGet("categories")]
        public async Task<IActionResult> Categories() => View(await _repo.GetCategoriesAsync());

        [HttpPost("categories/{id:int}/toggle")]
        public async Task<IActionResult> ToggleCategory(int id)
        {
            var c = await _categories.GetCategoryByIdAsync(id);
            if (c == null) return NotFoundPage("Category not found");
            await _categories.UpdateCategoryStatusAsync(id, !c.IsActive);
            Flash($"“{c.CategoryName}” is now {(c.IsActive ? "hidden from" : "visible in")} the app.");
            return Back("/admin/categories");
        }

        [HttpGet("ads")]
        public async Task<IActionResult> Ads()
        {
            try { return View(await _ads.GetAllAsync(null)); }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not load advertisements.");
                ViewBag.Error = "Advertisements could not be loaded. Make sure migration 001 has been run.";
                return View(new List<Models.Advertisement>());
            }
        }

        [HttpPost("ads/{id:int}/toggle")]
        public async Task<IActionResult> ToggleAd(int id)
        {
            var ad = await _ads.GetByIdAsync(id);
            if (ad == null) return NotFoundPage("Advertisement not found");
            await _ads.SetActiveAsync(id, !ad.IsActive);
            Flash($"“{ad.Title}” is now {(ad.IsActive ? "off" : "live")}.");
            return Back("/admin/ads");
        }

        [HttpPost("ads/{id:int}/delete")]
        public async Task<IActionResult> DeleteAd(int id)
        {
            var ad = await _ads.GetByIdAsync(id);
            if (ad == null) return NotFoundPage("Advertisement not found");
            await _ads.DeleteAsync(id);
            _images.Delete(ad.BannerImageUrl);
            Flash($"“{ad.Title}” deleted.");
            return Back("/admin/ads");
        }

        // ── categories: create / edit / delete (same rules as the mobile admin API) ─────

        [HttpPost("categories/create")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> CreateCategory(string categoryName, string? description, IFormFile? image)
        {
            var name = (categoryName ?? "").Trim();
            if (name.Length == 0 || name.Length > 150) { Flash("Category name is required (max 150 characters).", "error"); return Redirect("/admin/categories"); }
            if (description?.Length > 500) { Flash("Description can be at most 500 characters.", "error"); return Redirect("/admin/categories"); }
            if (await _categories.CategoryNameExistsAsync(name)) { Flash($"A category called “{name}” already exists.", "error"); return Redirect("/admin/categories"); }
            if (image != null && image.Length > 0 && ImageStorageService.Validate(image) is string imgErr) { Flash(imgErr, "error"); return Redirect("/admin/categories"); }

            string? url = null;
            try
            {
                if (image != null && image.Length > 0) url = await _images.SaveAsync(image, "categories");
                await _categories.CreateCategoryAsync(new Category { CategoryName = name, Description = Clean(description), ImageUrl = url, IsActive = true });
                Flash($"Category “{name}” created — it is visible in the app now.");
            }
            catch (Exception ex)
            {
                _images.Delete(url);
                _logger.LogError(ex, "Could not create category.");
                Flash("Could not create the category: " + ex.Message, "error");
            }
            return Redirect("/admin/categories");
        }

        [HttpPost("categories/{id:int}/edit")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> EditCategory(int id, string categoryName, string? description, IFormFile? image, bool removeImage = false)
        {
            var existing = await _categories.GetCategoryByIdAsync(id);
            if (existing == null) return NotFoundPage("Category not found");
            var name = (categoryName ?? "").Trim();
            if (name.Length == 0 || name.Length > 150) { Flash("Category name is required (max 150 characters).", "error"); return Redirect("/admin/categories"); }
            if (description?.Length > 500) { Flash("Description can be at most 500 characters.", "error"); return Redirect("/admin/categories"); }
            if (name != existing.CategoryName && await _categories.CategoryNameExistsAsync(name, excludeId: id))
            { Flash($"A category called “{name}” already exists.", "error"); return Redirect("/admin/categories"); }
            if (image != null && image.Length > 0 && ImageStorageService.Validate(image) is string imgErr) { Flash(imgErr, "error"); return Redirect("/admin/categories"); }

            string? newUrl = null;
            try
            {
                var url = removeImage ? null : existing.ImageUrl;
                if (image != null && image.Length > 0) url = newUrl = await _images.SaveAsync(image, "categories");
                await _categories.UpdateCategoryAsync(id, new UpdateCategoryRequestDto { CategoryName = name, Description = Clean(description) }, url);
                if (url != existing.ImageUrl) _images.Delete(existing.ImageUrl);
                Flash($"Category “{name}” saved.");
            }
            catch (Exception ex)
            {
                _images.Delete(newUrl);
                _logger.LogError(ex, "Could not update category {Id}.", id);
                Flash("Could not save the category: " + ex.Message, "error");
            }
            return Redirect("/admin/categories");
        }

        [HttpPost("categories/{id:int}/delete")]
        public async Task<IActionResult> DeleteCategory(int id)
        {
            var existing = await _categories.GetCategoryByIdAsync(id);
            if (existing == null) return NotFoundPage("Category not found");
            try
            {
                await _categories.DeleteCategoryAsync(id);
                _images.Delete(existing.ImageUrl);
                Flash($"Category “{existing.CategoryName}” deleted.");
            }
            catch (InvalidOperationException)
            {
                Flash($"“{existing.CategoryName}” is used by companies or requirements, so it can’t be deleted. Hide it instead.", "error");
            }
            return Redirect("/admin/categories");
        }

        // ── advertisements: create / edit ───────────────────────────────────────

        private static readonly string[] Placements = { "Home", "Business", "Sidebar" };

        [HttpPost("ads/create")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> CreateAd(string title, string placement, string? targetUrl, int displayOrder, bool isActive,
            DateTime? startDate, DateTime? endDate, IFormFile? image)
        {
            if (AdError(title, placement, targetUrl, startDate, endDate) is string err) { Flash(err, "error"); return Redirect("/admin/ads"); }
            if (image == null || image.Length == 0) { Flash("Please choose a banner image.", "error"); return Redirect("/admin/ads"); }
            if (ImageStorageService.Validate(image) is string imgErr) { Flash(imgErr, "error"); return Redirect("/admin/ads"); }

            string? url = null;
            try
            {
                url = await _images.SaveAsync(image, "ads");
                await _ads.CreateAsync(new Advertisement
                {
                    Title = title.Trim(), BannerImageUrl = url, Placement = placement, TargetUrl = Clean(targetUrl),
                    DisplayOrder = displayOrder, IsActive = isActive, StartDate = startDate, EndDate = endDate, CreatedBy = AdminId,
                });
                Flash($"Advertisement “{title.Trim()}” created{(isActive ? " and live" : " (off)")}.");
            }
            catch (Exception ex)
            {
                _images.Delete(url);
                _logger.LogError(ex, "Could not create advertisement.");
                Flash("Could not create the advertisement: " + ex.Message, "error");
            }
            return Redirect("/admin/ads");
        }

        [HttpPost("ads/{id:int}/edit")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> EditAd(int id, string title, string placement, string? targetUrl, int displayOrder, bool isActive,
            DateTime? startDate, DateTime? endDate, IFormFile? image)
        {
            var ad = await _ads.GetByIdAsync(id);
            if (ad == null) return NotFoundPage("Advertisement not found");
            if (AdError(title, placement, targetUrl, startDate, endDate) is string err) { Flash(err, "error"); return Redirect("/admin/ads"); }
            if (image != null && image.Length > 0 && ImageStorageService.Validate(image) is string imgErr) { Flash(imgErr, "error"); return Redirect("/admin/ads"); }

            string? newUrl = null;
            try
            {
                var oldUrl = ad.BannerImageUrl;
                if (image != null && image.Length > 0) ad.BannerImageUrl = newUrl = await _images.SaveAsync(image, "ads");
                ad.Title = title.Trim(); ad.Placement = placement; ad.TargetUrl = Clean(targetUrl); ad.DisplayOrder = displayOrder;
                ad.IsActive = isActive; ad.StartDate = startDate; ad.EndDate = endDate;   // empty date fields = no schedule
                await _ads.UpdateAsync(ad);
                if (newUrl != null) _images.Delete(oldUrl);
                Flash($"Advertisement “{ad.Title}” saved.");
            }
            catch (Exception ex)
            {
                _images.Delete(newUrl);
                _logger.LogError(ex, "Could not update advertisement {Id}.", id);
                Flash("Could not save the advertisement: " + ex.Message, "error");
            }
            return Redirect("/admin/ads");
        }

        private static string? AdError(string? title, string? placement, string? targetUrl, DateTime? start, DateTime? end)
        {
            if (string.IsNullOrWhiteSpace(title)) return "Title is required.";
            if (title.Trim().Length > 200) return "Title can be at most 200 characters.";
            if (!Placements.Contains(placement)) return "Placement must be Home, Business or Sidebar.";
            if (targetUrl?.Length > 500) return "Link can be at most 500 characters.";
            if (start.HasValue && end.HasValue && end < start) return "End date must be after the start date.";
            return null;
        }

        // ── subscription plans ──────────────────────────────────────────────────

        [HttpGet("plans")]
        public async Task<IActionResult> Plans()
        {
            var plans = await _plans.GetAllPlansAsync(onlyActive: false);
            var features = new Dictionary<int, List<PlanFeature>>();
            foreach (var p in plans) features[p.PlanId] = await _plans.GetFeaturesForPlanAsync(p.PlanId);
            ViewBag.Features = features;
            ViewBag.Subscribers = await _repo.GetActiveSubscriberCountsAsync();
            return View(plans.OrderByDescending(p => p.IsActive).ThenBy(p => p.Price).ToList());
        }

        [HttpPost("plans/create")]
        public async Task<IActionResult> CreatePlan(string planName, decimal price, int durationInDays, string? description)
        {
            if (PlanError(planName, price, durationInDays) is string err) { Flash(err, "error"); return Redirect("/admin/plans"); }
            var name = planName.Trim();
            if (await _plans.PlanNameExistsActiveAsync(name)) { Flash($"An active plan called “{name}” already exists.", "error"); return Redirect("/admin/plans"); }
            await _plans.CreatePlanAsync(new Plan { PlanName = name, Price = price, DurationInDays = durationInDays, Description = Clean(description), IsActive = true });
            Flash($"Plan “{name}” created — companies can choose it in the app now.");
            return Redirect("/admin/plans");
        }

        [HttpPost("plans/{id:int}/edit")]
        public async Task<IActionResult> EditPlan(int id, string planName, decimal price, int durationInDays, string? description)
        {
            var existing = await _plans.GetPlanByIdAsync(id);
            if (existing == null) return NotFoundPage("Plan not found");
            if (PlanError(planName, price, durationInDays) is string err) { Flash(err, "error"); return Redirect("/admin/plans"); }
            var name = planName.Trim();
            if (name != existing.PlanName && await _plans.PlanNameExistsActiveAsync(name, excludeId: id))
            { Flash($"An active plan called “{name}” already exists.", "error"); return Redirect("/admin/plans"); }
            existing.Description = null; // so an emptied description really clears
            await _plans.UpdatePlanAsync(id, new UpdatePlanRequestDto { PlanName = name, Price = price, DurationInDays = durationInDays, Description = Clean(description) }, existing);
            Flash($"Plan “{name}” saved.");
            return Redirect("/admin/plans");
        }

        [HttpPost("plans/{id:int}/toggle")]
        public async Task<IActionResult> TogglePlan(int id)
        {
            var existing = await _plans.GetPlanByIdAsync(id);
            if (existing == null) return NotFoundPage("Plan not found");
            if (!existing.IsActive && await _plans.PlanNameExistsActiveAsync(existing.PlanName, excludeId: id))
            { Flash($"Another active plan is already called “{existing.PlanName}”. Rename one first.", "error"); return Redirect("/admin/plans"); }
            await _plans.UpdatePlanStatusAsync(id, !existing.IsActive);
            Flash(existing.IsActive ? $"“{existing.PlanName}” deactivated — companies can no longer choose it." : $"“{existing.PlanName}” activated.");
            return Redirect("/admin/plans");
        }

        [HttpPost("plans/{id:int}/delete")]
        public async Task<IActionResult> DeletePlan(int id)
        {
            var existing = await _plans.GetPlanByIdAsync(id);
            if (existing == null) return NotFoundPage("Plan not found");
            try
            {
                await _plans.DeletePlanAsync(id);
                Flash($"Plan “{existing.PlanName}” deleted.");
            }
            catch (InvalidOperationException)
            {
                Flash($"“{existing.PlanName}” has subscriptions, so it can’t be deleted. Deactivate it instead.", "error");
            }
            return Redirect("/admin/plans");
        }

        [HttpPost("plans/{id:int}/features/add")]
        public async Task<IActionResult> AddPlanFeature(int id, string featureName, string? featureValue)
        {
            if (await _plans.GetPlanByIdAsync(id) == null) return NotFoundPage("Plan not found");
            if (FeatureError(featureName, featureValue) is string err) { Flash(err, "error"); return Redirect("/admin/plans"); }
            await _plans.CreatePlanFeatureAsync(new PlanFeature { PlanId = id, FeatureName = featureName.Trim(), FeatureValue = Clean(featureValue) });
            Flash($"Feature “{featureName.Trim()}” added.");
            return Redirect("/admin/plans");
        }

        [HttpPost("plans/features/{featureId:int}/edit")]
        public async Task<IActionResult> EditPlanFeature(int featureId, string featureName, string? featureValue)
        {
            if (await _plans.GetPlanFeatureByIdAsync(featureId) == null) return NotFoundPage("Feature not found");
            if (FeatureError(featureName, featureValue) is string err) { Flash(err, "error"); return Redirect("/admin/plans"); }
            await _plans.UpdatePlanFeatureAsync(featureId, new UpdatePlanFeatureRequestDto { FeatureName = featureName.Trim(), FeatureValue = Clean(featureValue) });
            Flash("Feature saved.");
            return Redirect("/admin/plans");
        }

        [HttpPost("plans/features/{featureId:int}/delete")]
        public async Task<IActionResult> DeletePlanFeature(int featureId)
        {
            var f = await _plans.GetPlanFeatureByIdAsync(featureId);
            if (f == null) return NotFoundPage("Feature not found");
            await _plans.DeletePlanFeatureAsync(featureId);
            Flash($"Feature “{f.FeatureName}” removed.");
            return Redirect("/admin/plans");
        }

        private static string? PlanError(string? name, decimal price, int days)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Plan name is required.";
            if (name.Trim().Length > 100) return "Plan name can be at most 100 characters.";
            if (price < 0) return "Price cannot be negative.";
            if (days < 1) return "Duration must be at least 1 day.";
            return null;
        }

        private static string? FeatureError(string? name, string? value)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Feature name is required.";
            if (name.Trim().Length > 150) return "Feature name can be at most 150 characters.";
            if (value?.Trim().Length > 255) return "Feature value can be at most 255 characters.";
            return null;
        }

        private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private IActionResult NotFoundPage(string title)
        {
            Response.StatusCode = 404;
            ViewBag.Title = title;
            return View("NotFound");
        }
    }
}

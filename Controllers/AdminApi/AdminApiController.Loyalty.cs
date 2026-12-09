using System.ComponentModel.DataAnnotations;
using Connect_Guru.Models.Loyalty;
using Connect_Guru.Services;
using Connect_Guru.Services.Loyalty;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers.AdminApi
{
    /// <summary>
    /// JSON version of the admin dashboard's "Loyalty &amp; Rewards" and "Support tickets" sections.
    /// Every write goes through the same service the web admin uses (same validation, audit log and notifications).
    /// Business-rule problems come back as 400 / 404 / 409 with a readable message.
    /// </summary>
    public partial class AdminApiController
    {
        // ── shaping helpers (C# tuples don't serialize to JSON, so they are turned into objects here) ──

        private static object MerchantView(BusinessLoyalty bl) => new
        {
            bl.Account, bl.EffectiveRule, bl.PendingReview,
            pointsPer100Rupees = bl.EffectiveRule == null ? 0 : Math.Round(bl.EffectiveRule.PointsPerRupee * 100m, 2),
            qrCodes = bl.QrCodes.Select(q => new { q.QrCodeId, q.Label, q.QrToken, qrPayload = ClaimService.QrPayload(q.QrToken), q.IsActive, q.CreatedAt, q.RevokedAt }),
            bl.RecentClaims, bl.Settlements, bl.Ledger, bl.StatusHistory,
        };

        private static object Paged<T>(List<T> items, int total, int page, int size, object? counts = null) =>
            new { items, total, page, pageSize = size, totalPages = (int)Math.Ceiling(total / (double)size), counts };

        private static object RuleView(RewardRule r) => new
        {
            r.RewardRuleId, r.RuleName, r.Scope, r.CategoryId, r.CategoryName, r.BusinessId, r.BusinessName,
            r.PointsPerRupee, pointsPer100Rupees = Math.Round(r.PointsPerRupee * 100m, 2),
            r.MaxPointsPerClaim, r.MinBillAmount, r.CommissionPercent, r.ValidFrom, r.ValidTo, r.IsActive, r.CreatedAt,
        };

        // ═══════════════════════ overview ═══════════════════════

        [HttpGet("loyalty/overview")]
        public async Task<IActionResult> LoyaltyOverview()
        {
            var o = await Svc<LoyaltyAdminService>().OverviewAsync();
            return OkData(new
            {
                o.CustomersWithPoints, o.PointsIssued, o.PointsLocked, o.PointsAvailable, o.PointsRedeemed, o.PointsExpired, o.PointsReversed,
                o.ClaimsToday, o.Claims7, o.Claims30, o.BillTotal30, o.PendingReview, o.RolledBack30, o.Corrected30,
                o.MerchantsEnrolled, o.MerchantsActive, o.MerchantsInactive, o.MerchantsSuspended, o.TotalOutstanding, o.Settled30,
                o.OpenFraudFlags, o.RedemptionsToFulfil, o.OpenTickets, o.LiveRewards, o.PointValue,
                daily = o.Daily.Select(d => new { date = d.Date, credited = d.Credited, redeemed = d.Redeemed, claims = d.Claims }),
                o.RecentClaims, o.AtRiskMerchants,
            });
        }

        /// <summary>Small numbers for menu badges (claims to review, open fraud flags, redemptions to fulfil, open tickets…).</summary>
        [HttpGet("loyalty/badges")]
        public async Task<IActionResult> LoyaltyBadges() => OkData(await Svc<LoyaltyAdminService>().NavCountsAsync());

        // ═══════════════════════ claims ═══════════════════════

        [HttpGet("loyalty/claims")]
        public async Task<IActionResult> LoyaltyClaims([FromQuery] string? status, [FromQuery] int? businessId, [FromQuery] string? q,
            [FromQuery] bool flagged = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
        {
            if (!string.IsNullOrEmpty(status) && status != "ToReview" && !ClaimStatus.All.Contains(status)) status = null;
            var (p, size) = (Pg(page), Size(pageSize));
            var (items, total, counts) = await Svc<LoyaltyAdminService>().ClaimsAsync(status, businessId, q, flagged, p, size);
            return OkData(Paged(items, total, p, size, counts));
        }

        /// <summary>txnRef = the CG-… reference or the numeric claim id.</summary>
        [HttpGet("loyalty/claims/{txnRef}")]
        public async Task<IActionResult> LoyaltyClaim(string txnRef)
        {
            var d = await Svc<LoyaltyAdminService>().ClaimDetailAsync(txnRef);
            return d == null ? NotFound(DTOs.ApiResponseDto.Fail("Claim not found.")) : OkData(d);
        }

        public class ReasonBody { public string? Reason { get; set; } }
        public class RequiredReasonBody { [Required(ErrorMessage = "Please give a reason.")] public string Reason { get; set; } = ""; }
        public class CorrectBody
        {
            [Range(0.01, 10_000_000, ErrorMessage = "Enter the correct bill amount.")] public decimal CorrectBillAmount { get; set; }
            [Required(ErrorMessage = "Please give a reason.")] public string Reason { get; set; } = "";
        }

        [HttpPost("loyalty/claims/{txnRef}/approve")]
        public async Task<IActionResult> LoyaltyApprove(string txnRef, [FromBody] ReasonBody? body)
        {
            var t = await Svc<ClaimService>().ApproveAsync(txnRef, ClaimActor.Admin(UserId), body?.Reason);
            return OkData(t, $"Claim {t.TxnRef} approved.");
        }

        [HttpPost("loyalty/claims/{txnRef}/correct")]
        public async Task<IActionResult> LoyaltyCorrect(string txnRef, [FromBody] CorrectBody body)
        {
            var t = await Svc<ClaimService>().CorrectAsync(txnRef, ClaimActor.Admin(UserId), body.CorrectBillAmount, body.Reason);
            return OkData(t, $"Corrected to ₹{t.BillAmount:N2} — {t.Points:N0} points. The customer was notified.");
        }

        [HttpPost("loyalty/claims/{txnRef}/rollback")]
        public async Task<IActionResult> LoyaltyRollback(string txnRef, [FromBody] RequiredReasonBody body)
        {
            var t = await Svc<ClaimService>().RollbackAsync(txnRef, ClaimActor.Admin(UserId), body.Reason);
            return OkData(t, $"Claim {t.TxnRef} rolled back. The customer was notified.");
        }

        // ═══════════════════════ merchants ═══════════════════════

        [HttpGet("loyalty/merchants")]
        public async Task<IActionResult> LoyaltyMerchants([FromQuery] string? status, [FromQuery] string? q)
        {
            var svc = Svc<LoyaltyAdminService>();
            var cfg = await Svc<LoyaltySettingsService>().GetAsync();
            var merchants = await svc.MerchantsAsync(string.IsNullOrEmpty(status) ? null : status, q);
            var enrollable = (await svc.EnrollableBusinessesAsync()).Select(b => new { businessId = b.Id, businessName = b.Name, city = b.City });
            return OkData(new
            {
                merchants,
                enrollable,
                defaults = new { amountLimit = cfg.DefaultMerchantAmountLimit, settlementCycleDays = cfg.DefaultSettlementCycleDays },
            });
        }

        [HttpGet("loyalty/merchants/{businessId:int}")]
        public async Task<IActionResult> LoyaltyMerchant(int businessId)
        {
            var bl = await Svc<LoyaltyAdminService>().BusinessLoyaltyAsync(businessId);
            return bl.Account == null
                ? NotFound(DTOs.ApiResponseDto.Fail("This company is not enrolled in rewards."))
                : OkData(MerchantView(bl));
        }

        public class EnrollBody
        {
            [Range(1, int.MaxValue, ErrorMessage = "Choose a company.")] public int BusinessId { get; set; }
            public decimal? AmountLimit { get; set; }
            public int? SettlementCycleDays { get; set; }
        }
        public class LimitsBody
        {
            public decimal AmountLimit { get; set; }
            public int SettlementCycleDays { get; set; }
        }
        public class LabelBody { [StringLength(100)] public string? Label { get; set; } }

        [HttpPost("loyalty/merchants/enroll")]
        public async Task<IActionResult> LoyaltyEnroll([FromBody] EnrollBody body)
        {
            await Svc<MerchantService>().EnrollAsync(body.BusinessId, body.AmountLimit, body.SettlementCycleDays, UserId, Ip);
            return Done("Company enrolled — a QR code was created and the owner was notified.");
        }

        [HttpPut("loyalty/merchants/{businessId:int}/limits")]
        public async Task<IActionResult> LoyaltyLimits(int businessId, [FromBody] LimitsBody body)
        {
            await Svc<MerchantService>().UpdateLimitsAsync(businessId, body.AmountLimit, body.SettlementCycleDays, UserId, Ip);
            return Done("Limits saved and re-checked.");
        }

        [HttpPost("loyalty/merchants/{businessId:int}/suspend")]
        public async Task<IActionResult> LoyaltySuspend(int businessId, [FromBody] ReasonBody? body)
        {
            await Svc<MerchantService>().SetSuspendedAsync(businessId, true, body?.Reason, UserId, Ip);
            return Done("Rewards suspended for this merchant.");
        }

        [HttpPost("loyalty/merchants/{businessId:int}/unsuspend")]
        public async Task<IActionResult> LoyaltyUnsuspend(int businessId)
        {
            await Svc<MerchantService>().SetSuspendedAsync(businessId, false, null, UserId, Ip);
            return Done("Suspension lifted — limits re-checked.");
        }

        [HttpPost("loyalty/merchants/{businessId:int}/unenroll")]
        public async Task<IActionResult> LoyaltyUnenroll(int businessId)
        {
            await Svc<MerchantService>().UnenrollAsync(businessId, UserId, Ip);
            return Done("Company removed from the rewards programme. Its QR codes were deactivated.");
        }

        [HttpPost("loyalty/merchants/{businessId:int}/qr-codes")]
        public async Task<IActionResult> LoyaltyQrCreate(int businessId, [FromBody] LabelBody? body)
        {
            var q = await Svc<MerchantService>().CreateQrAsync(businessId, body?.Label, UserId, "Admin", Ip);
            return OkData(MerchantService.ToQrDto(q), "New QR code created.");
        }

        [HttpPost("loyalty/merchants/{businessId:int}/qr-codes/{qrCodeId:int}/revoke")]
        public async Task<IActionResult> LoyaltyQrRevoke(int businessId, int qrCodeId)
        {
            await Svc<MerchantService>().RevokeQrAsync(businessId, qrCodeId, UserId, "Admin", Ip);
            return Done("QR code deactivated — it can no longer be scanned.");
        }

        [HttpGet("loyalty/settlements")]
        public async Task<IActionResult> LoyaltySettlements([FromQuery] string? status, [FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
        {
            var (p, size) = (Pg(page), Size(pageSize));
            var (items, total) = await Svc<LoyaltyAdminService>().SettlementsAsync(string.IsNullOrEmpty(status) ? null : status, q, p, size);
            return OkData(Paged(items, total, p, size));
        }

        // ═══════════════════════ reward rules ═══════════════════════

        [HttpGet("loyalty/rules")]
        public async Task<IActionResult> LoyaltyRules()
        {
            var svc = Svc<LoyaltyAdminService>();
            return OkData(new
            {
                rules = (await svc.RulesAsync()).Select(RuleView),
                categories = (await svc.CategoryOptionsAsync()).Select(c => new { categoryId = c.Id, name = c.Name }),
                businesses = (await svc.BusinessOptionsAsync()).Select(b => new { businessId = b.Id, name = b.Name }),
            });
        }

        public class RuleBody
        {
            [Required(ErrorMessage = "Rule name is required.")] public string RuleName { get; set; } = "";
            /// <summary>Global | Category | Business</summary>
            [Required] public string Scope { get; set; } = "Global";
            public int? CategoryId { get; set; }
            public int? BusinessId { get; set; }
            /// <summary>Points for every ₹100 of bill, e.g. 20.</summary>
            public decimal PointsPer100Rupees { get; set; }
            public int? MaxPointsPerClaim { get; set; }
            public decimal? MinBillAmount { get; set; }
            public decimal? CommissionPercent { get; set; }
            public DateTime? ValidFrom { get; set; }
            public DateTime? ValidTo { get; set; }
            public bool IsActive { get; set; } = true;
        }

        private RewardRule ToRule(int id, RuleBody b) => new()
        {
            RewardRuleId = id, RuleName = b.RuleName ?? "", Scope = b.Scope ?? "", CategoryId = b.CategoryId, BusinessId = b.BusinessId,
            PointsPerRupee = Math.Round(b.PointsPer100Rupees / 100m, 4), MaxPointsPerClaim = b.MaxPointsPerClaim, MinBillAmount = b.MinBillAmount,
            CommissionPercent = b.CommissionPercent, ValidFrom = b.ValidFrom, ValidTo = b.ValidTo, IsActive = b.IsActive,
        };

        [HttpPost("loyalty/rules")]
        public async Task<IActionResult> LoyaltyRuleCreate([FromBody] RuleBody body)
        {
            await Svc<LoyaltyAdminService>().SaveRuleAsync(ToRule(0, body), UserId, Ip);
            return Done("Rule created. New claims use it immediately.");
        }

        [HttpPut("loyalty/rules/{id:int}")]
        public async Task<IActionResult> LoyaltyRuleUpdate(int id, [FromBody] RuleBody body)
        {
            if (await Svc<LoyaltyAdminService>().RuleAsync(id) == null) return NotFound(DTOs.ApiResponseDto.Fail("Rule not found."));
            await Svc<LoyaltyAdminService>().SaveRuleAsync(ToRule(id, body), UserId, Ip);
            return Done("Rule saved. New claims use it immediately.");
        }

        public class ActiveBody { public bool Active { get; set; } }

        [HttpPatch("loyalty/rules/{id:int}/active")]
        public async Task<IActionResult> LoyaltyRuleToggle(int id, [FromBody] ActiveBody body)
        {
            await Svc<LoyaltyAdminService>().SetRuleActiveAsync(id, body.Active, UserId, Ip);
            return Done(body.Active ? "Rule activated." : "Rule deactivated.");
        }

        [HttpDelete("loyalty/rules/{id:int}")]
        public async Task<IActionResult> LoyaltyRuleDelete(int id)
        {
            await Svc<LoyaltyAdminService>().DeleteRuleAsync(id, UserId, Ip);
            return Done("Rule deleted.");
        }

        // ═══════════════════════ rewards marketplace ═══════════════════════

        [HttpGet("loyalty/rewards")]
        public async Task<IActionResult> LoyaltyRewards([FromQuery] int? categoryId, [FromQuery] string? q)
        {
            var m = Svc<MarketplaceService>();
            return OkData(new
            {
                items = await m.AdminItemsAsync(categoryId, q),
                categories = await m.AdminCategoriesAsync(),
                businesses = (await Svc<LoyaltyAdminService>().BusinessOptionsAsync()).Select(b => new { businessId = b.Id, name = b.Name }),
                fulfilmentTypes = new[] { FulfilmentType.VoucherCode, FulfilmentType.Physical, FulfilmentType.Digital, FulfilmentType.PartnerRedeem },
            });
        }

        [HttpGet("loyalty/rewards/{id:int}")]
        public async Task<IActionResult> LoyaltyReward(int id)
        {
            var m = Svc<MarketplaceService>();
            var item = await m.AdminItemAsync(id);
            if (item == null) return NotFound(DTOs.ApiResponseDto.Fail("Reward not found."));
            var (available, assigned, voided, expired) = await m.CodeStatsAsync(id);
            return OkData(new { item, codes = new { available, assigned, @void = voided, expired } });
        }

        public class RewardCategoryBody
        {
            [Required(ErrorMessage = "Name is required.")] public string Name { get; set; } = "";
            public int DisplayOrder { get; set; }
            public bool IsActive { get; set; } = true;
        }

        [HttpPost("loyalty/reward-categories")]
        public async Task<IActionResult> RewardCategoryCreate([FromBody] RewardCategoryBody body)
        {
            await Svc<MarketplaceService>().SaveCategoryAsync(null, body.Name, body.DisplayOrder, body.IsActive, null, UserId, Ip);
            return Done("Reward category created.");
        }

        [HttpPut("loyalty/reward-categories/{id:int}")]
        public async Task<IActionResult> RewardCategoryUpdate(int id, [FromBody] RewardCategoryBody body)
        {
            await Svc<MarketplaceService>().SaveCategoryAsync(id, body.Name, body.DisplayOrder, body.IsActive, null, UserId, Ip);
            return Done("Reward category saved.");
        }

        [HttpDelete("loyalty/reward-categories/{id:int}")]
        public async Task<IActionResult> RewardCategoryDelete(int id)
        {
            await Svc<MarketplaceService>().DeleteCategoryAsync(id, UserId, Ip);
            return Done("Reward category deleted.");
        }

        /// <summary>multipart/form-data so an image can be attached.</summary>
        public class RewardForm
        {
            public int RewardCategoryId { get; set; }
            public int? PartnerBusinessId { get; set; }
            public string Title { get; set; } = "";
            public string? Description { get; set; }
            public int PointsCost { get; set; }
            public decimal? MrpAmount { get; set; }
            /// <summary>VoucherCode | Physical | Digital | PartnerRedeem</summary>
            public string FulfilmentType { get; set; } = "";
            public int? StockQuantity { get; set; }
            public int? PerUserLimit { get; set; }
            public DateTime? ValidFrom { get; set; }
            public DateTime? ValidTo { get; set; }
            public string? Terms { get; set; }
            public int DisplayOrder { get; set; }
            public bool IsActive { get; set; }
            public IFormFile? Image { get; set; }
            public bool RemoveImage { get; set; }
        }

        [HttpPost("loyalty/rewards")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public Task<IActionResult> LoyaltyRewardCreate([FromForm] RewardForm form) => SaveReward(0, form);

        [HttpPut("loyalty/rewards/{id:int}")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public Task<IActionResult> LoyaltyRewardUpdate(int id, [FromForm] RewardForm form) => SaveReward(id, form);

        private async Task<IActionResult> SaveReward(int id, RewardForm f)
        {
            var market = Svc<MarketplaceService>();
            var images = Svc<ImageStorageService>();
            if (f.Image is { Length: > 0 } && ImageStorageService.Validate(f.Image) is string imgErr)
                return BadRequest(DTOs.ApiResponseDto.Fail(imgErr));
            var existing = id > 0 ? await market.AdminItemAsync(id) : null;
            if (id > 0 && existing == null) return NotFound(DTOs.ApiResponseDto.Fail("Reward not found."));

            var item = new RewardItem
            {
                RewardItemId = id, RewardCategoryId = f.RewardCategoryId, PartnerBusinessId = f.PartnerBusinessId, Title = f.Title ?? "",
                Description = string.IsNullOrWhiteSpace(f.Description) ? null : f.Description.Trim(), PointsCost = f.PointsCost, MrpAmount = f.MrpAmount,
                FulfilmentType = f.FulfilmentType ?? "", StockQuantity = f.StockQuantity, PerUserLimit = f.PerUserLimit, ValidFrom = f.ValidFrom, ValidTo = f.ValidTo,
                Terms = string.IsNullOrWhiteSpace(f.Terms) ? null : f.Terms.Trim(), DisplayOrder = f.DisplayOrder, IsActive = f.IsActive,
                ImageUrl = f.RemoveImage ? null : existing?.ImageUrl,
            };
            if (MarketplaceService.ValidateItem(item) is string err) return BadRequest(DTOs.ApiResponseDto.Fail(err));

            string? newUrl = null;
            try
            {
                if (f.Image is { Length: > 0 }) item.ImageUrl = newUrl = await images.SaveAsync(f.Image, "rewards");
                var savedId = await market.SaveItemAsync(item, UserId, Ip);
                if (existing?.ImageUrl != null && existing.ImageUrl != item.ImageUrl) images.Delete(existing.ImageUrl);
                return OkData(await market.AdminItemAsync(id > 0 ? id : savedId),
                    id > 0 ? $"“{item.Title}” saved." : $"“{item.Title}” added to the marketplace.");
            }
            catch
            {
                images.Delete(newUrl);
                throw;
            }
        }

        [HttpPatch("loyalty/rewards/{id:int}/active")]
        public async Task<IActionResult> LoyaltyRewardToggle(int id, [FromBody] ActiveBody body)
        {
            await Svc<MarketplaceService>().SetItemActiveAsync(id, body.Active, UserId, Ip);
            return Done(body.Active ? "Reward is live in the app." : "Reward hidden from the app.");
        }

        [HttpDelete("loyalty/rewards/{id:int}")]
        public async Task<IActionResult> LoyaltyRewardDelete(int id)
        {
            var img = await Svc<MarketplaceService>().DeleteItemAsync(id, UserId, Ip);
            Svc<ImageStorageService>().Delete(img);
            return Done("Reward deleted.");
        }

        public class CodesBody
        {
            /// <summary>One voucher code per line (commas also work).</summary>
            [Required(ErrorMessage = "Paste at least one code.")] public string Codes { get; set; } = "";
            public DateTime? ExpiresAt { get; set; }
        }

        [HttpPost("loyalty/rewards/{id:int}/codes")]
        public async Task<IActionResult> LoyaltyRewardCodes(int id, [FromBody] CodesBody body)
        {
            var (added, skipped) = await Svc<MarketplaceService>().AddCodesAsync(id, body.Codes, body.ExpiresAt, UserId, Ip);
            return OkData(new { added, skipped }, $"{added} code(s) added" + (skipped > 0 ? $", {skipped} duplicate(s) skipped." : "."));
        }

        // ═══════════════════════ redemptions ═══════════════════════

        [HttpGet("loyalty/redemptions")]
        public async Task<IActionResult> LoyaltyRedemptions([FromQuery] string? status, [FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
        {
            var (p, size) = (Pg(page), Size(pageSize));
            var (items, total, counts) = await Svc<LoyaltyAdminService>().RedemptionsAsync(string.IsNullOrEmpty(status) ? null : status, q, p, size);
            return OkData(Paged(items, total, p, size, counts));
        }

        [HttpPost("loyalty/redemptions/{redemptionRef}/fulfil")]
        public async Task<IActionResult> LoyaltyFulfil(string redemptionRef)
        {
            await Svc<MarketplaceService>().FulfilAsync(redemptionRef, UserId, Ip);
            return Done("Marked as fulfilled — the customer was notified.");
        }

        [HttpPost("loyalty/redemptions/{redemptionRef}/cancel")]
        public async Task<IActionResult> LoyaltyCancelRedemption(string redemptionRef, [FromBody] ReasonBody? body)
        {
            await Svc<MarketplaceService>().CancelAsync(redemptionRef, null, UserId, body?.Reason, Ip);
            return Done("Redemption cancelled — points refunded to the customer.");
        }

        // ═══════════════════════ wallets ═══════════════════════

        [HttpGet("loyalty/wallets")]
        public async Task<IActionResult> LoyaltyWallets([FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
        {
            var (p, size) = (Pg(page), Size(pageSize));
            var (items, total) = await Svc<LoyaltyAdminService>().WalletsAsync(q, p, size);
            var pointValue = (await Svc<LoyaltySettingsService>().GetAsync()).PointValueInRupees;
            var rows = items.Select(x => new
            {
                x.W.UserId, customerName = x.Name, phoneNumber = x.Phone,
                x.W.AvailablePoints, x.W.LockedPoints, availableValueInRupees = Math.Round(x.W.AvailablePoints * pointValue, 2),
                x.W.LifetimeEarned, x.W.LifetimeRedeemed, x.W.LifetimeExpired, x.W.LifetimeReversed, nextUnlockAt = x.Next,
            }).ToList();
            return OkData(Paged(rows, total, p, size));
        }

        public class CreditBody
        {
            [Range(1, 1_000_000, ErrorMessage = "Points must be between 1 and 10,00,000.")] public int Points { get; set; }
            [Required(ErrorMessage = "Please give a reason.")] public string Reason { get; set; } = "";
        }

        [HttpPost("loyalty/wallets/{userId:int}/credit")]
        public async Task<IActionResult> LoyaltyCredit(int userId, [FromBody] CreditBody body)
        {
            await Svc<WalletService>().CreditAsync(userId, body.Points, body.Reason, UserId, Ip);
            return Done($"{body.Points:N0} bonus points added. The customer was notified.");
        }

        // ═══════════════════════ fraud, settings, audit ═══════════════════════

        /// <summary>status = Open (default) | Dismissed | Confirmed | All</summary>
        [HttpGet("loyalty/fraud")]
        public async Task<IActionResult> LoyaltyFraud([FromQuery] string? status = "Open", [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
        {
            if (status == "All") status = null;
            else if (status is not ("Open" or "Dismissed" or "Confirmed")) status = "Open";
            var (p, size) = (Pg(page), Size(pageSize));
            var (items, total, counts) = await Svc<LoyaltyAdminService>().FraudAsync(status, p, size);
            return OkData(Paged(items, total, p, size, counts));
        }

        [HttpPatch("loyalty/fraud/{id:long}")]
        public async Task<IActionResult> LoyaltyFraudReview(long id, [FromBody] StatusBody body)
        {
            await Svc<LoyaltyAdminService>().ReviewFraudAsync(id, body.Status, UserId, Ip);
            return Done(body.Status == "Open" ? "Flag re-opened." : $"Flag marked {body.Status.ToLowerInvariant()}.");
        }

        [HttpGet("loyalty/settings")]
        public async Task<IActionResult> LoyaltySettings()
        {
            var all = await Svc<LoyaltySettingsService>().GetAllAsync();
            return OkData(all.Select(s => new
            {
                key = s.SettingKey, value = s.SettingValue, s.Description, s.UpdatedAt,
                editable = LoyaltySettingsService.Rules.ContainsKey(s.SettingKey),
                min = LoyaltySettingsService.Rules.TryGetValue(s.SettingKey, out var r) ? r.Min : (decimal?)null,
                max = LoyaltySettingsService.Rules.TryGetValue(s.SettingKey, out var r2) ? r2.Max : (decimal?)null,
                wholeNumber = LoyaltySettingsService.Rules.TryGetValue(s.SettingKey, out var r3) && r3.Integer,
            }));
        }

        /// <summary>Body: { "values": { "PointLockHours": "24", "AutoApproveAfterHours": "24" } } — send only what changed.</summary>
        public class SettingsBody { [Required] public Dictionary<string, string> Values { get; set; } = new(); }

        [HttpPut("loyalty/settings")]
        public async Task<IActionResult> LoyaltySettingsSave([FromBody] SettingsBody body)
        {
            var unknown = body.Values.Keys.Where(k => !LoyaltySettingsService.Rules.ContainsKey(k)).ToList();
            if (unknown.Count > 0) return BadRequest(DTOs.ApiResponseDto.Fail("Unknown setting(s): " + string.Join(", ", unknown)));
            var changes = await Svc<LoyaltySettingsService>().UpdateAsync(body.Values, UserId);
            if (changes.Count == 0) return Done("No changes.");
            await using (var conn = await Svc<LoyaltyDb>().OpenAsync())
                await LoyaltyLedger.AuditAsync(conn, null, UserId, "Admin", "Settings.Update", "LoyaltySettings", null,
                    changes.ToDictionary(c => c.Key, c => c.Value.Old), changes.ToDictionary(c => c.Key, c => c.Value.New), Ip);
            return Done($"{changes.Count} setting(s) saved. They apply to new claims from now on (within a minute).");
        }

        [HttpGet("loyalty/audit")]
        public async Task<IActionResult> LoyaltyAudit([FromQuery] string? entity, [FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
        {
            var (p, size) = (Pg(page), Size(pageSize));
            var (items, total) = await Svc<LoyaltyAdminService>().AuditLogAsync(string.IsNullOrEmpty(entity) ? null : entity, q, p, size);
            return OkData(Paged(items, total, p, size));
        }

        // ═══════════════════════ support tickets ═══════════════════════

        [HttpGet("support/tickets")]
        public async Task<IActionResult> SupportTickets([FromQuery] string? status, [FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
        {
            if (!string.IsNullOrEmpty(status) && !TicketStatus.All.Contains(status)) status = null;
            var (p, size) = (Pg(page), Size(pageSize));
            var (items, total, counts) = await Svc<SupportService>().AdminListAsync(status, q, p, size);
            return OkData(Paged(items, total, p, size, counts));
        }

        [HttpGet("support/tickets/{ticketRef}")]
        public async Task<IActionResult> SupportTicket(string ticketRef)
        {
            var t = await Svc<SupportService>().AdminGetAsync(ticketRef);
            return t == null ? NotFound(DTOs.ApiResponseDto.Fail("Ticket not found.")) : OkData(t);
        }

        public class ReplyBody
        {
            [Required(ErrorMessage = "Write a reply.")] public string Message { get; set; } = "";
            /// <summary>Optional: also change the status (Open | InProgress | Resolved | Closed).</summary>
            public string? Status { get; set; }
        }

        [HttpPost("support/tickets/{ticketRef}/reply")]
        public async Task<IActionResult> SupportReply(string ticketRef, [FromBody] ReplyBody body)
        {
            await Svc<SupportService>().AdminReplyAsync(ticketRef, UserId, body.Message, string.IsNullOrEmpty(body.Status) ? null : body.Status);
            return Done("Reply sent — the customer was notified.");
        }

        public class TicketStatusBody
        {
            [Required] public string Status { get; set; } = "";
            /// <summary>Optional: Low | Normal | High</summary>
            public string? Priority { get; set; }
        }

        [HttpPatch("support/tickets/{ticketRef}")]
        public async Task<IActionResult> SupportStatus(string ticketRef, [FromBody] TicketStatusBody body)
        {
            await Svc<SupportService>().AdminSetStatusAsync(ticketRef, body.Status, string.IsNullOrEmpty(body.Priority) ? null : body.Priority, UserId, Ip);
            return Done("Ticket updated.");
        }
    }
}

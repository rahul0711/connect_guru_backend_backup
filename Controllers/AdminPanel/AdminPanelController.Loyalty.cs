using Connect_Guru.Models.Loyalty;
using Connect_Guru.Services;
using Connect_Guru.Services.Loyalty;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers.AdminPanel
{
    /// <summary>
    /// Loyalty & rewards section of the admin web dashboard (PDF p.9 "CG Admin Panel"):
    /// merchant onboarding, reward formula, settlement control, transaction audit,
    /// marketplace management, analytics & fraud monitoring, support tickets.
    /// </summary>
    public partial class AdminPanelController
    {
        private T Svc<T>() where T : notnull => HttpContext.RequestServices.GetRequiredService<T>();
        private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

        /// <summary>Runs an admin write, flashes its success message or the business-rule error, then redirects.</summary>
        private async Task<IActionResult> Do(Func<Task<string>> work, string fallbackUrl)
        {
            try { Flash(await work()); }
            catch (LoyaltyException ex) { Flash(ex.Message, "error"); }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Admin loyalty action failed: {Path}", Request.Path);
                Flash("Something went wrong — nothing was changed. Please try again.", "error");
            }
            return Back(fallbackUrl);
        }

        private static (int, int) Pg(int page) => (Math.Max(1, page), 25);

        // ═══════════════════════ overview ═══════════════════════

        [HttpGet("loyalty")]
        public async Task<IActionResult> Loyalty() => View("LoyaltyOverview", await Svc<LoyaltyAdminService>().OverviewAsync());

        // ═══════════════════════ claims (transaction audit) ═══════════════════════

        [HttpGet("loyalty/claims")]
        public async Task<IActionResult> LoyaltyClaims(string? status, int? merchant, string? q, bool flagged = false, int page = 1)
        {
            if (!string.IsNullOrEmpty(status) && status != "ToReview" && !ClaimStatus.All.Contains(status)) status = null;
            var (p, size) = Pg(page);
            var (items, total, counts) = await Svc<LoyaltyAdminService>().ClaimsAsync(status, merchant, q, flagged, p, size);
            ViewBag.Status = status; ViewBag.Q = q; ViewBag.Flagged = flagged; ViewBag.Merchant = merchant; ViewBag.Counts = counts;
            return View("LoyaltyClaims", new Models.AdminPanel.PagedResult<RewardTransaction> { Items = items, Total = total, Page = p, PageSize = size });
        }

        [HttpGet("loyalty/claims/{txnRef}")]
        public async Task<IActionResult> LoyaltyClaim(string txnRef)
        {
            var d = await Svc<LoyaltyAdminService>().ClaimDetailAsync(txnRef);
            return d == null ? NotFoundPage("Claim not found") : View("LoyaltyClaim", d);
        }

        [HttpPost("loyalty/claims/{txnRef}/approve")]
        public Task<IActionResult> LoyaltyApprove(string txnRef, string? reason) => Do(async () =>
        {
            await Svc<ClaimService>().ApproveAsync(txnRef, ClaimActor.Admin(AdminId), reason);
            return $"Claim {txnRef} approved.";
        }, $"/admin/loyalty/claims/{txnRef}");

        [HttpPost("loyalty/claims/{txnRef}/correct")]
        public Task<IActionResult> LoyaltyCorrect(string txnRef, decimal correctBillAmount, string reason) => Do(async () =>
        {
            var t = await Svc<ClaimService>().CorrectAsync(txnRef, ClaimActor.Admin(AdminId), correctBillAmount, reason);
            return $"Corrected to ₹{t.BillAmount:N2} — {t.Points:N0} points. The customer was notified.";
        }, $"/admin/loyalty/claims/{txnRef}");

        [HttpPost("loyalty/claims/{txnRef}/rollback")]
        public Task<IActionResult> LoyaltyRollback(string txnRef, string reason) => Do(async () =>
        {
            await Svc<ClaimService>().RollbackAsync(txnRef, ClaimActor.Admin(AdminId), reason);
            return $"Claim {txnRef} rolled back. The customer was notified.";
        }, $"/admin/loyalty/claims/{txnRef}");

        // ═══════════════════════ merchants (onboarding + settlement control) ═══════════════════════

        [HttpGet("loyalty/merchants")]
        public async Task<IActionResult> LoyaltyMerchants(string? status, string? q)
        {
            var svc = Svc<LoyaltyAdminService>();
            ViewBag.Status = status; ViewBag.Q = q;
            ViewBag.Enrollable = await svc.EnrollableBusinessesAsync();
            ViewBag.Config = await Svc<LoyaltySettingsService>().GetAsync();
            return View("LoyaltyMerchants", await svc.MerchantsAsync(status, q));
        }

        [HttpGet("loyalty/merchants/{businessId:int}")]
        public async Task<IActionResult> LoyaltyMerchant(int businessId)
        {
            var bl = await Svc<LoyaltyAdminService>().BusinessLoyaltyAsync(businessId);
            if (bl.Account == null) return NotFoundPage("This company is not enrolled in rewards");
            return View("LoyaltyMerchant", bl);
        }

        [HttpGet("loyalty/merchants/{businessId:int}/qr/{qrCodeId:int}/print")]
        public async Task<IActionResult> LoyaltyQrPrint(int businessId, int qrCodeId)
        {
            var account = await Svc<MerchantService>().GetAccountAsync(businessId);
            var qr = (await Svc<MerchantService>().GetQrCodesAsync(businessId)).FirstOrDefault(q => q.QrCodeId == qrCodeId);
            if (account == null || qr == null) return NotFoundPage("QR code not found");
            ViewBag.BusinessName = account.BusinessName;
            return View("LoyaltyQrPrint", qr);
        }

        [HttpPost("loyalty/merchants/enroll")]
        public Task<IActionResult> LoyaltyEnroll(int businessId, decimal? amountLimit, int? settlementCycleDays) => Do(async () =>
        {
            await Svc<MerchantService>().EnrollAsync(businessId, amountLimit, settlementCycleDays, AdminId, Ip);
            return "Company enrolled — a QR code was created and the owner was notified.";
        }, "/admin/loyalty/merchants");

        [HttpPost("loyalty/merchants/{businessId:int}/limits")]
        public Task<IActionResult> LoyaltyLimits(int businessId, decimal amountLimit, int settlementCycleDays) => Do(async () =>
        {
            await Svc<MerchantService>().UpdateLimitsAsync(businessId, amountLimit, settlementCycleDays, AdminId, Ip);
            return "Limits saved and re-checked.";
        }, $"/admin/loyalty/merchants/{businessId}");

        [HttpPost("loyalty/merchants/{businessId:int}/suspend")]
        public Task<IActionResult> LoyaltySuspend(int businessId, string? reason) => Do(async () =>
        {
            await Svc<MerchantService>().SetSuspendedAsync(businessId, true, reason, AdminId, Ip);
            return "Rewards suspended for this merchant.";
        }, $"/admin/loyalty/merchants/{businessId}");

        [HttpPost("loyalty/merchants/{businessId:int}/unsuspend")]
        public Task<IActionResult> LoyaltyUnsuspend(int businessId) => Do(async () =>
        {
            await Svc<MerchantService>().SetSuspendedAsync(businessId, false, null, AdminId, Ip);
            return "Suspension lifted — limits re-checked.";
        }, $"/admin/loyalty/merchants/{businessId}");

        [HttpPost("loyalty/merchants/{businessId:int}/unenroll")]
        public async Task<IActionResult> LoyaltyUnenroll(int businessId)
        {
            try
            {
                await Svc<MerchantService>().UnenrollAsync(businessId, AdminId, Ip);
                Flash("Company removed from the rewards programme. Its QR codes were deactivated.");
                return Redirect("/admin/loyalty/merchants");
            }
            catch (LoyaltyException ex) { Flash(ex.Message, "error"); return Back($"/admin/loyalty/merchants/{businessId}"); }
        }

        [HttpPost("loyalty/merchants/{businessId:int}/qr")]
        public Task<IActionResult> LoyaltyQrCreate(int businessId, string? label) => Do(async () =>
        {
            await Svc<MerchantService>().CreateQrAsync(businessId, label, AdminId, "Admin", Ip);
            return "New QR code created.";
        }, $"/admin/loyalty/merchants/{businessId}");

        [HttpPost("loyalty/merchants/{businessId:int}/qr/{qrCodeId:int}/revoke")]
        public Task<IActionResult> LoyaltyQrRevoke(int businessId, int qrCodeId) => Do(async () =>
        {
            await Svc<MerchantService>().RevokeQrAsync(businessId, qrCodeId, AdminId, "Admin", Ip);
            return "QR code deactivated — it can no longer be scanned.";
        }, $"/admin/loyalty/merchants/{businessId}");

        [HttpGet("loyalty/settlements")]
        public async Task<IActionResult> LoyaltySettlements(string? status, string? q, int page = 1)
        {
            var (p, size) = Pg(page);
            var (items, total) = await Svc<LoyaltyAdminService>().SettlementsAsync(status, q, p, size);
            ViewBag.Status = status; ViewBag.Q = q;
            return View("LoyaltySettlements", new Models.AdminPanel.PagedResult<MerchantSettlement> { Items = items, Total = total, Page = p, PageSize = size });
        }

        // ═══════════════════════ reward rules (formula) ═══════════════════════

        [HttpGet("loyalty/rules")]
        public async Task<IActionResult> LoyaltyRules()
        {
            var svc = Svc<LoyaltyAdminService>();
            ViewBag.Categories = await svc.CategoryOptionsAsync();
            ViewBag.Businesses = await svc.BusinessOptionsAsync();
            return View("LoyaltyRules", await svc.RulesAsync());
        }

        [HttpPost("loyalty/rules/save")]
        public Task<IActionResult> LoyaltyRuleSave(int ruleId, string ruleName, string scope, int? categoryId, int? businessId,
            decimal pointsPer100, int? maxPointsPerClaim, decimal? minBillAmount, decimal? commissionPercent,
            DateTime? validFrom, DateTime? validTo, bool isActive) => Do(async () =>
        {
            await Svc<LoyaltyAdminService>().SaveRuleAsync(new RewardRule
            {
                RewardRuleId = ruleId, RuleName = ruleName ?? "", Scope = scope ?? "", CategoryId = categoryId, BusinessId = businessId,
                PointsPerRupee = Math.Round(pointsPer100 / 100m, 4), MaxPointsPerClaim = maxPointsPerClaim, MinBillAmount = minBillAmount,
                CommissionPercent = commissionPercent, ValidFrom = validFrom, ValidTo = validTo, IsActive = isActive,
            }, AdminId, Ip);
            return ruleId > 0 ? "Rule saved. New claims use it immediately." : "Rule created.";
        }, "/admin/loyalty/rules");

        [HttpPost("loyalty/rules/{id:int}/toggle")]
        public Task<IActionResult> LoyaltyRuleToggle(int id, bool active) => Do(async () =>
        {
            await Svc<LoyaltyAdminService>().SetRuleActiveAsync(id, active, AdminId, Ip);
            return active ? "Rule activated." : "Rule deactivated.";
        }, "/admin/loyalty/rules");

        [HttpPost("loyalty/rules/{id:int}/delete")]
        public Task<IActionResult> LoyaltyRuleDelete(int id) => Do(async () =>
        {
            await Svc<LoyaltyAdminService>().DeleteRuleAsync(id, AdminId, Ip);
            return "Rule deleted.";
        }, "/admin/loyalty/rules");

        // ═══════════════════════ marketplace ═══════════════════════

        [HttpGet("loyalty/rewards")]
        public async Task<IActionResult> LoyaltyRewards(int? category, string? q)
        {
            var m = Svc<MarketplaceService>();
            ViewBag.Categories = await m.AdminCategoriesAsync();
            ViewBag.Businesses = await Svc<LoyaltyAdminService>().BusinessOptionsAsync();
            ViewBag.Category = category; ViewBag.Q = q;
            return View("LoyaltyRewards", await m.AdminItemsAsync(category, q));
        }

        [HttpPost("loyalty/rewards/categories/save")]
        public Task<IActionResult> LoyaltyRewardCategorySave(int? id, string name, int displayOrder, bool isActive) => Do(async () =>
        {
            await Svc<MarketplaceService>().SaveCategoryAsync(id is > 0 ? id : null, name, displayOrder, isActive, null, AdminId, Ip);
            return "Reward category saved.";
        }, "/admin/loyalty/rewards");

        [HttpPost("loyalty/rewards/categories/{id:int}/delete")]
        public Task<IActionResult> LoyaltyRewardCategoryDelete(int id) => Do(async () =>
        {
            await Svc<MarketplaceService>().DeleteCategoryAsync(id, AdminId, Ip);
            return "Reward category deleted.";
        }, "/admin/loyalty/rewards");

        [HttpPost("loyalty/rewards/save")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> LoyaltyRewardSave(int rewardItemId, int rewardCategoryId, int? partnerBusinessId, string title, string? description,
            int pointsCost, decimal? mrpAmount, string fulfilmentType, int? stockQuantity, int? perUserLimit, DateTime? validFrom, DateTime? validTo,
            string? terms, int displayOrder, bool isActive, IFormFile? image, bool removeImage = false)
        {
            var market = Svc<MarketplaceService>();
            var images = Svc<ImageStorageService>();
            if (image is { Length: > 0 } && ImageStorageService.Validate(image) is string imgErr) { Flash(imgErr, "error"); return Redirect("/admin/loyalty/rewards"); }
            var existing = rewardItemId > 0 ? await market.AdminItemAsync(rewardItemId) : null;
            if (rewardItemId > 0 && existing == null) return NotFoundPage("Reward not found");

            var item = new RewardItem
            {
                RewardItemId = rewardItemId, RewardCategoryId = rewardCategoryId, PartnerBusinessId = partnerBusinessId, Title = title ?? "",
                Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(), PointsCost = pointsCost, MrpAmount = mrpAmount,
                FulfilmentType = fulfilmentType ?? "", StockQuantity = stockQuantity, PerUserLimit = perUserLimit, ValidFrom = validFrom, ValidTo = validTo,
                Terms = string.IsNullOrWhiteSpace(terms) ? null : terms.Trim(), DisplayOrder = displayOrder, IsActive = isActive,
                ImageUrl = removeImage ? null : existing?.ImageUrl,
            };
            if (MarketplaceService.ValidateItem(item) is string err) { Flash(err, "error"); return Redirect("/admin/loyalty/rewards"); }

            string? newUrl = null;
            try
            {
                if (image is { Length: > 0 }) item.ImageUrl = newUrl = await images.SaveAsync(image, "rewards");
                await market.SaveItemAsync(item, AdminId, Ip);
                if (existing?.ImageUrl != null && existing.ImageUrl != item.ImageUrl) images.Delete(existing.ImageUrl);
                Flash(rewardItemId > 0 ? $"“{item.Title}” saved." : $"“{item.Title}” added to the marketplace.");
            }
            catch (LoyaltyException ex) { images.Delete(newUrl); Flash(ex.Message, "error"); }
            catch (Exception ex)
            {
                images.Delete(newUrl);
                _logger.LogError(ex, "Could not save reward item.");
                Flash("Could not save the reward. Please try again.", "error");
            }
            return Redirect("/admin/loyalty/rewards");
        }

        [HttpPost("loyalty/rewards/{id:int}/toggle")]
        public Task<IActionResult> LoyaltyRewardToggle(int id, bool active) => Do(async () =>
        {
            await Svc<MarketplaceService>().SetItemActiveAsync(id, active, AdminId, Ip);
            return active ? "Reward is live in the app." : "Reward hidden from the app.";
        }, "/admin/loyalty/rewards");

        [HttpPost("loyalty/rewards/{id:int}/delete")]
        public Task<IActionResult> LoyaltyRewardDelete(int id) => Do(async () =>
        {
            var img = await Svc<MarketplaceService>().DeleteItemAsync(id, AdminId, Ip);
            Svc<ImageStorageService>().Delete(img);
            return "Reward deleted.";
        }, "/admin/loyalty/rewards");

        [HttpPost("loyalty/rewards/{id:int}/codes")]
        public Task<IActionResult> LoyaltyRewardCodes(int id, string codes, DateTime? expiresAt) => Do(async () =>
        {
            var (added, skipped) = await Svc<MarketplaceService>().AddCodesAsync(id, codes, expiresAt, AdminId, Ip);
            return $"{added} code(s) added" + (skipped > 0 ? $", {skipped} duplicate(s) skipped." : ".");
        }, "/admin/loyalty/rewards");

        [HttpGet("loyalty/redemptions")]
        public async Task<IActionResult> LoyaltyRedemptions(string? status, string? q, int page = 1)
        {
            var (p, size) = Pg(page);
            var (items, total, counts) = await Svc<LoyaltyAdminService>().RedemptionsAsync(status, q, p, size);
            ViewBag.Status = status; ViewBag.Q = q; ViewBag.Counts = counts;
            return View("LoyaltyRedemptions", new Models.AdminPanel.PagedResult<Redemption> { Items = items, Total = total, Page = p, PageSize = size });
        }

        [HttpPost("loyalty/redemptions/{redemptionRef}/fulfil")]
        public Task<IActionResult> LoyaltyFulfil(string redemptionRef) => Do(async () =>
        {
            await Svc<MarketplaceService>().FulfilAsync(redemptionRef, AdminId, Ip);
            return "Marked as fulfilled — the customer was notified.";
        }, "/admin/loyalty/redemptions");

        [HttpPost("loyalty/redemptions/{redemptionRef}/cancel")]
        public Task<IActionResult> LoyaltyCancelRedemption(string redemptionRef, string? reason) => Do(async () =>
        {
            await Svc<MarketplaceService>().CancelAsync(redemptionRef, null, AdminId, reason, Ip);
            return "Redemption cancelled — points refunded to the customer.";
        }, "/admin/loyalty/redemptions");

        // ═══════════════════════ wallets ═══════════════════════

        [HttpGet("loyalty/wallets")]
        public async Task<IActionResult> LoyaltyWallets(string? q, int page = 1)
        {
            var (p, size) = Pg(page);
            var (items, total) = await Svc<LoyaltyAdminService>().WalletsAsync(q, p, size);
            ViewBag.Q = q; ViewBag.Total = total; ViewBag.Page = p; ViewBag.PageSize = size;
            ViewBag.Config = await Svc<LoyaltySettingsService>().GetAsync();
            return View("LoyaltyWallets", items);
        }

        [HttpPost("loyalty/wallets/{userId:int}/credit")]
        public Task<IActionResult> LoyaltyCredit(int userId, int points, string reason) => Do(async () =>
        {
            await Svc<WalletService>().CreditAsync(userId, points, reason, AdminId, Ip);
            return $"{points:N0} bonus points added. The customer was notified.";
        }, $"/admin/customers/{userId}#loyalty");

        // ═══════════════════════ fraud, settings, audit ═══════════════════════

        [HttpGet("loyalty/fraud")]
        public async Task<IActionResult> LoyaltyFraud(string? status = "Open", int page = 1)
        {
            if (status == "All") status = null;
            else if (status is not ("Open" or "Dismissed" or "Confirmed")) status = "Open";
            var (p, size) = Pg(page);
            var (items, total, counts) = await Svc<LoyaltyAdminService>().FraudAsync(status, p, size);
            ViewBag.Status = status; ViewBag.Counts = counts;
            return View("LoyaltyFraud", new Models.AdminPanel.PagedResult<FraudFlag> { Items = items, Total = total, Page = p, PageSize = size });
        }

        [HttpPost("loyalty/fraud/{id:long}/review")]
        public Task<IActionResult> LoyaltyFraudReview(long id, string status) => Do(async () =>
        {
            await Svc<LoyaltyAdminService>().ReviewFraudAsync(id, status, AdminId, Ip);
            return status == "Open" ? "Flag re-opened." : $"Flag marked {status.ToLowerInvariant()}.";
        }, "/admin/loyalty/fraud");

        [HttpGet("loyalty/settings")]
        public async Task<IActionResult> LoyaltySettings() => View("LoyaltySettings", await Svc<LoyaltySettingsService>().GetAllAsync());

        [HttpPost("loyalty/settings")]
        public Task<IActionResult> LoyaltySettingsSave() => Do(async () =>
        {
            var values = Request.Form.Where(kv => LoyaltySettingsService.Rules.ContainsKey(kv.Key))
                .ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
            // unchecked checkbox → not posted
            if (Request.Form.ContainsKey("__hasScratch")) values["ScratchCardEnabled"] = Request.Form.ContainsKey("ScratchCardEnabled") ? "1" : "0";
            var changes = await Svc<LoyaltySettingsService>().UpdateAsync(values, AdminId);
            if (changes.Count == 0) return "No changes.";
            await using (var conn = await Svc<LoyaltyDb>().OpenAsync())
                await LoyaltyLedger.AuditAsync(conn, null, AdminId, "Admin", "Settings.Update", "LoyaltySettings", null,
                    changes.ToDictionary(c => c.Key, c => c.Value.Old), changes.ToDictionary(c => c.Key, c => c.Value.New), Ip);
            return $"{changes.Count} setting(s) saved. They apply to new claims from now on.";
        }, "/admin/loyalty/settings");

        [HttpGet("loyalty/audit")]
        public async Task<IActionResult> LoyaltyAudit(string? entity, string? q, int page = 1)
        {
            var (p, size) = Pg(page);
            var (items, total) = await Svc<LoyaltyAdminService>().AuditLogAsync(entity, q, p, size);
            ViewBag.Entity = entity; ViewBag.Q = q;
            return View("LoyaltyAudit", new Models.AdminPanel.PagedResult<AuditLog> { Items = items, Total = total, Page = p, PageSize = size });
        }

        // ═══════════════════════ support tickets ═══════════════════════

        [HttpGet("support")]
        public async Task<IActionResult> SupportTickets(string? status, string? q, int page = 1)
        {
            if (!string.IsNullOrEmpty(status) && !TicketStatus.All.Contains(status)) status = null;
            var (p, size) = Pg(page);
            var (items, total, counts) = await Svc<SupportService>().AdminListAsync(status, q, p, size);
            ViewBag.Status = status; ViewBag.Q = q; ViewBag.Counts = counts;
            return View("SupportTickets", new Models.AdminPanel.PagedResult<SupportTicket> { Items = items, Total = total, Page = p, PageSize = size });
        }

        [HttpGet("support/{ticketRef}")]
        public async Task<IActionResult> SupportTicket(string ticketRef)
        {
            var t = await Svc<SupportService>().AdminGetAsync(ticketRef);
            return t == null ? NotFoundPage("Ticket not found") : View("SupportTicket", t);
        }

        [HttpPost("support/{ticketRef}/reply")]
        public Task<IActionResult> SupportReply(string ticketRef, string message, string? status) => Do(async () =>
        {
            await Svc<SupportService>().AdminReplyAsync(ticketRef, AdminId, message, string.IsNullOrEmpty(status) ? null : status);
            return "Reply sent — the customer was notified.";
        }, $"/admin/support/{ticketRef}");

        [HttpPost("support/{ticketRef}/status")]
        public Task<IActionResult> SupportStatus(string ticketRef, string status, string? priority) => Do(async () =>
        {
            await Svc<SupportService>().AdminSetStatusAsync(ticketRef, status, string.IsNullOrEmpty(priority) ? null : priority, AdminId, Ip);
            return "Ticket updated.";
        }, $"/admin/support/{ticketRef}");
    }
}

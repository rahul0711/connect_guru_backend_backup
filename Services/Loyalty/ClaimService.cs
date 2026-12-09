using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Connect_Guru.DTOs.Loyalty;
using Connect_Guru.Models.Loyalty;
using MySql.Data.MySqlClient;
using static Connect_Guru.Services.Loyalty.LoyaltyDb;
using static Connect_Guru.Services.Loyalty.LoyaltyLedger;

namespace Connect_Guru.Services.Loyalty
{
    /// <summary>Who is acting on a claim: the merchant (scoped to their business) or an admin.</summary>
    public record ClaimActor(int UserId, string Type, int? BusinessScope)
    {
        public static ClaimActor Merchant(int userId, int businessId) => new(userId, "Merchant", businessId);
        public static ClaimActor Admin(int userId) => new(userId, "Admin", null);
    }

    /// <summary>
    /// Reward claims (PDF p.3–4, p.8): scan merchant QR → enter bill → points credited LOCKED →
    /// merchant may approve / correct / roll back inside the action window → auto-approved after it.
    /// </summary>
    public class ClaimService
    {
        public const decimal MaxBillAmount = 1_000_000m;
        private const int ScratchCardValidDays = 7;
        private static readonly Regex TokenRx = new("([A-Za-z0-9_-]{16,64})$", RegexOptions.Compiled);

        private readonly LoyaltyDb _db;
        private readonly LoyaltySettingsService _settings;
        private readonly NotificationService _notify;
        private readonly ILogger<ClaimService> _logger;

        public ClaimService(LoyaltyDb db, LoyaltySettingsService settings, NotificationService notify, ILogger<ClaimService> logger)
        {
            _db = db; _settings = settings; _notify = notify; _logger = logger;
        }

        public static string QrPayload(string token) => $"connectguru://reward?qr={token}";

        /// <summary>Accepts the raw token or any scanned text ending in the token (URL, deep link…).</summary>
        public static string? ParseQrToken(string? scanned)
        {
            if (string.IsNullOrWhiteSpace(scanned)) return null;
            var m = TokenRx.Match(scanned.Trim());
            return m.Success ? m.Groups[1].Value : null;
        }

        // ═══════════════════════ customer: QR preview & claim ═══════════════════════

        private record QrTarget(int QrCodeId, int BusinessId, string BusinessName, int OwnerUserId, string BusinessStatus,
            string? City, string? Categories, string? ImageUrl);

        private static async Task<QrTarget?> FindQrAsync(MySqlConnection conn, MySqlTransaction? tx, string token) =>
            await FirstAsync(conn, tx, @"
                SELECT q.QrCodeId, b.BusinessId, b.BusinessName, b.OwnerUserId, b.Status, b.City,
                       (SELECT GROUP_CONCAT(c.CategoryName SEPARATOR ', ') FROM BusinessCategories bc
                          INNER JOIN Categories c ON c.CategoryId = bc.CategoryId WHERE bc.BusinessId = b.BusinessId) AS Categories,
                       (SELECT bi.ImageUrl FROM BusinessImages bi WHERE bi.BusinessId = b.BusinessId ORDER BY bi.DisplayOrder, bi.BusinessImageId LIMIT 1) AS ImageUrl
                FROM MerchantQrCodes q INNER JOIN Businesses b ON b.BusinessId = q.BusinessId
                WHERE q.QrToken = @T AND q.IsActive = 1",
                r => new QrTarget(I(r, "QrCodeId"), I(r, "BusinessId"), S(r, "BusinessName"), I(r, "OwnerUserId"), S(r, "Status"),
                                  SN(r, "City"), SN(r, "Categories"), SN(r, "ImageUrl")),
                ("@T", token));

        /// <summary>Most specific active rule wins: Business &gt; Category &gt; Global (newest first within a scope).</summary>
        public static async Task<RewardRule?> ResolveRuleAsync(MySqlConnection conn, MySqlTransaction? tx, int businessId, DateTime now) =>
            await FirstAsync(conn, tx, @"
                SELECT * FROM RewardRules
                WHERE IsActive = 1 AND (ValidFrom IS NULL OR ValidFrom <= @Now) AND (ValidTo IS NULL OR ValidTo >= @Now)
                  AND ((Scope = 'Business' AND BusinessId = @B)
                    OR (Scope = 'Category' AND CategoryId IN (SELECT CategoryId FROM BusinessCategories WHERE BusinessId = @B))
                    OR Scope = 'Global')
                ORDER BY CASE Scope WHEN 'Business' THEN 0 WHEN 'Category' THEN 1 ELSE 2 END, RewardRuleId DESC
                LIMIT 1", MapRule, ("@B", businessId), ("@Now", now));

        public static RewardRule MapRule(MySqlDataReader r) => new()
        {
            RewardRuleId = I(r, "RewardRuleId"), RuleName = S(r, "RuleName"), Scope = S(r, "Scope"),
            CategoryId = IN(r, "CategoryId"), BusinessId = IN(r, "BusinessId"), PointsPerRupee = D(r, "PointsPerRupee"),
            MaxPointsPerClaim = IN(r, "MaxPointsPerClaim"), MinBillAmount = DN(r, "MinBillAmount"),
            CommissionPercent = DN(r, "CommissionPercent"), ValidFrom = TN(r, "ValidFrom"), ValidTo = TN(r, "ValidTo"),
            IsActive = B(r, "IsActive"), CreatedAt = T(r, "CreatedAt"),
            CategoryName = HasColumn(r, "CategoryName") ? SN(r, "CategoryName") : null,
            BusinessName = HasColumn(r, "BusinessName") ? SN(r, "BusinessName") : null,
        };

        public static int CalcPoints(decimal bill, decimal pointsPerRupee, int? cap)
        {
            var pts = (int)Math.Min(int.MaxValue, Math.Floor(bill * pointsPerRupee));
            return cap.HasValue ? Math.Min(pts, cap.Value) : pts;
        }

        /// <summary>What the merchant owes Connect Guru for a claim: commission % of the bill, or the points' rupee value when no commission is set.</summary>
        public static decimal CalcLiability(decimal bill, int points, decimal? commissionPercent, decimal pointValue) =>
            commissionPercent.HasValue
                ? Math.Round(bill * commissionPercent.Value / 100m, 2, MidpointRounding.AwayFromZero)
                : Math.Round(points * pointValue, 2, MidpointRounding.AwayFromZero);

        public async Task<QrPreviewDto> PreviewAsync(string scanned, int? userId)
        {
            var token = ParseQrToken(scanned) ?? throw LoyaltyException.BadRequest("This is not a Connect Guru merchant QR code.");
            var cfg = await _settings.GetAsync();
            await using var conn = await _db.OpenAsync();
            var q = await FindQrAsync(conn, null, token) ?? throw LoyaltyException.NotFound("This QR code is not active. Please ask the merchant for their current Connect Guru QR.");
            var now = await NowAsync(conn, null);
            var acct = await FirstAsync(conn, null, MerchantSelect + " WHERE a.BusinessId = @B", MapMerchant, ("@B", q.BusinessId));
            var rule = await ResolveRuleAsync(conn, null, q.BusinessId, now);

            var (canEarn, msg) = EarnState(q.BusinessStatus, acct, rule, userId == q.OwnerUserId);
            return new QrPreviewDto
            {
                BusinessId = q.BusinessId, BusinessName = q.BusinessName, City = q.City, Categories = q.Categories, ImageUrl = q.ImageUrl,
                CanEarn = canEarn, Message = msg,
                PointsPer100Rupees = rule == null ? 0 : Math.Round(rule.PointsPerRupee * 100m, 2),
                MinBillAmount = rule?.MinBillAmount ?? cfg.MinBillAmount,
                LockHours = cfg.EffectiveLockHours,
            };
        }

        private static (bool, string) EarnState(string businessStatus, MerchantLoyaltyAccount? acct, RewardRule? rule, bool isOwner)
        {
            if (isOwner) return (false, "You can't earn rewards at your own business.");
            if (!string.Equals(businessStatus, "Approved", StringComparison.OrdinalIgnoreCase) || acct == null || !acct.IsEnrolled)
                return (false, "This merchant is not part of Connect Guru rewards.");
            if (acct.LoyaltyStatus == MerchantStatus.Suspended)
                return (false, "Merchant inactive — rewards at this merchant are paused.");
            if (acct.LoyaltyStatus != MerchantStatus.Active || (acct.OutstandingAmount > 0 && acct.OutstandingAmount >= acct.AmountLimit))
                return (false, "Merchant inactive — rewards resume once the merchant settles with Connect Guru.");
            if (rule == null || rule.PointsPerRupee <= 0)
                return (false, "Rewards are not available at this merchant right now.");
            return (true, "Enter your bill amount and tap Get Rewards.");
        }

        private record ClaimOutcome(long TxnId, bool Existing, string? RejectRule = null, string? RejectSeverity = null,
            string? RejectDetails = null, int RejectStatus = 0, string? RejectMessage = null,
            int OwnerUserId = 0, string BusinessName = "", int Points = 0, decimal Bill = 0, string? MerchantNewStatus = null,
            decimal Outstanding = 0, string? FlagRule = null, string? FlagDetails = null);

        public async Task<ClaimDto> CreateClaimAsync(int userId, CreateClaimRequestDto dto, string? ip)
        {
            var token = ParseQrToken(dto.QrCode) ?? throw LoyaltyException.BadRequest("This is not a Connect Guru merchant QR code.");
            var bill = Math.Round(dto.BillAmount, 2, MidpointRounding.AwayFromZero);
            if (bill <= 0 || bill > MaxBillAmount) throw LoyaltyException.BadRequest("Enter a bill amount between ₹0.01 and ₹10,00,000.");
            var clientId = string.IsNullOrWhiteSpace(dto.ClientRequestId) ? null : dto.ClientRequestId.Trim();
            var billNo = string.IsNullOrWhiteSpace(dto.BillNumber) ? null : dto.BillNumber.Trim();
            var cfg = await _settings.GetAsync();

            ClaimOutcome outcome;
            try
            {
                outcome = await _db.InTransactionAsync(async (conn, tx) =>
                {
                    var q = await FindQrAsync(conn, tx, token)
                        ?? throw LoyaltyException.NotFound("This QR code is not active. Please ask the merchant for their current Connect Guru QR.");
                    var now = await NowAsync(conn, tx);

                    // lock order: merchant account first (serialises claims per merchant → duplicate checks are race-free)
                    var acct = await LockMerchantAsync(conn, tx, q.BusinessId);
                    var rule = await ResolveRuleAsync(conn, tx, q.BusinessId, now);
                    var (canEarn, msg) = EarnState(q.BusinessStatus, acct, rule, userId == q.OwnerUserId);
                    if (!canEarn) throw new LoyaltyException(userId == q.OwnerUserId ? 403 : 409, msg);

                    // idempotent retry from the app
                    if (clientId != null)
                    {
                        var existing = await ScalarAsync(conn, tx, "SELECT RewardTransactionId FROM RewardTransactions WHERE UserId = @U AND ClientRequestId = @C",
                            ("@U", userId), ("@C", clientId));
                        if (existing != null) return new ClaimOutcome(Convert.ToInt64(existing), true);
                    }

                    var minBill = rule!.MinBillAmount ?? cfg.MinBillAmount;
                    if (bill < minBill) throw LoyaltyException.BadRequest($"The minimum bill to earn points here is ₹{minBill:0.##}.");

                    // fraud / duplicate guards (PDF p.10)
                    var today = now.Date;
                    var todayCount = Convert.ToInt32(await ScalarAsync(conn, tx, @"SELECT COUNT(*) FROM RewardTransactions
                        WHERE UserId = @U AND BusinessId = @B AND ClaimedAt >= @D AND Status <> 'Rejected'",
                        ("@U", userId), ("@B", q.BusinessId), ("@D", today)));
                    if (todayCount >= cfg.MaxClaimsPerUserPerMerchantPerDay)
                        return new ClaimOutcome(0, false, "Velocity", "Low",
                            $"{todayCount} claims today at this merchant (limit {cfg.MaxClaimsPerUserPerMerchantPerDay}); attempted ₹{bill}.",
                            429, $"You've reached today's limit of {cfg.MaxClaimsPerUserPerMerchantPerDay} reward claims at this merchant.",
                            BusinessName: q.BusinessName);

                    var dup = await ScalarAsync(conn, tx, @"SELECT TxnRef FROM RewardTransactions
                        WHERE UserId = @U AND BusinessId = @B AND OriginalBillAmount = @A AND Status <> 'RolledBack'
                          AND ClaimedAt >= @Since LIMIT 1",
                        ("@U", userId), ("@B", q.BusinessId), ("@A", bill), ("@Since", now.AddMinutes(-10)));
                    if (dup != null)
                        return new ClaimOutcome(0, false, "DuplicateClaim", "Medium",
                            $"Same amount ₹{bill} claimed again within 10 minutes (earlier claim {dup}).",
                            409, "This looks like a duplicate — you already claimed rewards for this amount here a few minutes ago.",
                            BusinessName: q.BusinessName);

                    if (billNo != null)
                    {
                        var sameBill = await ScalarAsync(conn, tx, @"SELECT TxnRef FROM RewardTransactions
                            WHERE BusinessId = @B AND BillNumber = @N AND Status <> 'RolledBack' LIMIT 1", ("@B", q.BusinessId), ("@N", billNo));
                        if (sameBill != null)
                            return new ClaimOutcome(0, false, "DuplicateBill", "High",
                                $"Bill number '{billNo}' was already claimed ({sameBill}).",
                                409, "Rewards for this bill number have already been claimed.", BusinessName: q.BusinessName);
                    }

                    var points = CalcPoints(bill, rule.PointsPerRupee, rule.MaxPointsPerClaim);
                    if (points <= 0) throw LoyaltyException.BadRequest("This bill amount is too small to earn points.");
                    var liability = CalcLiability(bill, points, rule.CommissionPercent, cfg.PointValueInRupees);

                    var lockUntil = now.AddHours(cfg.EffectiveLockHours);
                    var deadline = now.AddHours(cfg.EffectiveActionHours);
                    var expires = now.AddMonths(cfg.PointExpiryMonths);
                    var txnRef = NewRef("CG", now);

                    var txnId = await InsertAsync(conn, tx, @"
                        INSERT INTO RewardTransactions (TxnRef, UserId, BusinessId, QrCodeId, ClientRequestId, BillAmount, OriginalBillAmount, BillNumber,
                            Points, OriginalPoints, RewardRuleId, PointsPerRupeeApplied, CommissionPercentApplied, MerchantLiability, Status,
                            ClaimedAt, LockUntil, ActionDeadline, DeviceId, IpAddress, Latitude, Longitude)
                        VALUES (@Ref, @U, @B, @Q, @C, @Bill, @Bill, @BN, @P, @P, @R, @PPR, @CP, @L, 'Pending', @Now, @LU, @AD, @Dev, @Ip, @Lat, @Lng)",
                        ("@Ref", txnRef), ("@U", userId), ("@B", q.BusinessId), ("@Q", q.QrCodeId), ("@C", clientId), ("@Bill", bill),
                        ("@BN", billNo), ("@P", points), ("@R", rule.RewardRuleId), ("@PPR", rule.PointsPerRupee), ("@CP", rule.CommissionPercent),
                        ("@L", liability), ("@Now", now), ("@LU", lockUntil), ("@AD", deadline), ("@Dev", dto.DeviceId),
                        ("@Ip", ip), ("@Lat", dto.Latitude), ("@Lng", dto.Longitude));

                    var wallet = await LockWalletAsync(conn, tx, userId);
                    var batchId = await InsertBatchAsync(conn, tx, userId, "Purchase", txnId, points, BatchStatus.Locked, now, lockUntil, expires);
                    await ApplyWalletAsync(conn, tx, wallet, 0, points, "Credit", points, batchId, "RewardTransaction", txnId,
                        $"Purchase at {q.BusinessName} (locked until {lockUntil:d MMM, h:mm tt})", earned: points);

                    await ApplyDuesAsync(conn, tx, acct!, liability, "Liability", "RewardTransaction", txnId, $"Claim {txnRef}: ₹{bill} bill", now);
                    var newStatus = await EvaluateMerchantStatusAsync(conn, tx, acct!, now, null);
                    await AddClaimActionAsync(conn, tx, txnId, "Created", null, bill, null, points, userId, "Customer", null, now);

                    if (cfg.ScratchCardEnabled)
                    {
                        var maxBonus = Math.Clamp(points / 20, 1, 50);   // up to 5 % of the points, max 50
                        var bonus = RandomNumberGenerator.GetInt32(1, maxBonus + 1);
                        await ExecAsync(conn, tx, @"INSERT INTO ScratchCards (UserId, RewardTransactionId, BonusPoints, Status, CreatedAt, ExpiresAt)
                                                    VALUES (@U, @T, @P, 'Unscratched', @Now, @E)",
                            ("@U", userId), ("@T", txnId), ("@P", bonus), ("@Now", now), ("@E", now.AddDays(ScratchCardValidDays)));
                    }

                    // non-blocking outlier flag
                    string? flagRule = null, flagDetails = null;
                    var avg = await ScalarAsync(conn, tx, @"SELECT AVG(OriginalBillAmount) FROM RewardTransactions
                        WHERE BusinessId = @B AND ClaimedAt >= @Since AND RewardTransactionId <> @T HAVING COUNT(*) >= 5",
                        ("@B", q.BusinessId), ("@Since", now.AddDays(-90)), ("@T", txnId));
                    var avgAmt = avg == null ? 0m : Convert.ToDecimal(avg);
                    if (bill >= 25000m || (avgAmt > 0 && bill >= avgAmt * 5 && bill >= 2000m))
                    {
                        flagRule = "AmountOutlier";
                        flagDetails = $"Bill ₹{bill} vs merchant 90-day average ₹{Math.Round(avgAmt, 2)}.";
                        await AddFraudFlagAsync(conn, tx, txnId, userId, q.BusinessId, flagRule, bill >= 100000m ? "High" : "Medium", flagDetails);
                    }

                    return new ClaimOutcome(txnId, false, OwnerUserId: q.OwnerUserId, BusinessName: q.BusinessName, Points: points,
                        Bill: bill, MerchantNewStatus: newStatus, Outstanding: acct!.OutstandingAmount, FlagRule: flagRule, FlagDetails: flagDetails);
                });
            }
            catch (MySqlException ex) when (ex.Number == 1062)
            {
                throw LoyaltyException.Conflict("This claim was already submitted.");
            }

            if (outcome.RejectRule != null)
            {
                // record the blocked attempt outside the rolled-back work
                try
                {
                    await using var conn = await _db.OpenAsync();
                    var businessId = await ScalarAsync(conn, null, "SELECT BusinessId FROM MerchantQrCodes WHERE QrToken = @T", ("@T", token));
                    await AddFraudFlagAsync(conn, null, null, userId, businessId == null ? null : Convert.ToInt32(businessId),
                        outcome.RejectRule, outcome.RejectSeverity ?? "Medium", outcome.RejectDetails ?? "");
                }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not record fraud flag {Rule}.", outcome.RejectRule); }
                throw new LoyaltyException(outcome.RejectStatus, outcome.RejectMessage ?? "Claim not allowed.");
            }

            if (!outcome.Existing)
            {
                var txn = await GetTxnAsync(outcome.TxnId);
                await _notify.NotifyAsync(userId, $"You earned {outcome.Points:N0} points 🎉",
                    $"{outcome.Points:N0} points from {outcome.BusinessName} are in your wallet — locked for {cfg.EffectiveLockHours} hours while the merchant verifies.",
                    "PointsEarned", "RewardTransaction", RefId(outcome.TxnId));
                await _notify.NotifyAsync(outcome.OwnerUserId, "New reward claim to review",
                    $"₹{outcome.Bill:N2} bill — {outcome.Points:N0} points (claim {txn?.TxnRef}). Review, correct or roll back within {cfg.EffectiveActionHours} hours.",
                    "RewardClaim", "RewardTransaction", RefId(outcome.TxnId));
                if (outcome.MerchantNewStatus == MerchantStatus.Inactive)
                    await _notify.NotifyAsync(outcome.OwnerUserId, "Rewards paused — settlement due",
                        $"Your outstanding dues reached ₹{outcome.Outstanding:N2}. Settle them in the app to resume rewards.",
                        "MerchantInactive", "Business", null);
            }
            return await GetCustomerClaimAsync(userId, (await GetTxnAsync(outcome.TxnId))!.TxnRef)
                   ?? throw new InvalidOperationException("Claim disappeared after commit.");
        }

        public async Task AttachBillImageAsync(int userId, string txnRef, string imageUrl)
        {
            await using var conn = await _db.OpenAsync();
            var n = await ExecAsync(conn, null, @"UPDATE RewardTransactions SET BillImageUrl = @I
                WHERE TxnRef = @R AND UserId = @U AND Status IN ('Pending','Approved','Corrected') AND ActionDeadline > NOW()",
                ("@I", imageUrl), ("@R", txnRef), ("@U", userId));
            if (n == 0) throw LoyaltyException.NotFound("Claim not found, or it can no longer be changed.");
        }

        // ═══════════════════════ reads ═══════════════════════

        private const string TxnSelect = @"
            SELECT t.*, b.BusinessName, u.FullName AS CustomerName, u.PhoneNumber AS CustomerPhone
            FROM RewardTransactions t
            INNER JOIN Businesses b ON b.BusinessId = t.BusinessId
            INNER JOIN Users u ON u.UserId = t.UserId";

        public static RewardTransaction MapTxn(MySqlDataReader r) => new()
        {
            RewardTransactionId = L(r, "RewardTransactionId"), TxnRef = S(r, "TxnRef"), UserId = I(r, "UserId"),
            CustomerName = HasColumn(r, "CustomerName") ? SN(r, "CustomerName") : null,
            CustomerPhone = HasColumn(r, "CustomerPhone") ? SN(r, "CustomerPhone") : null,
            BusinessId = I(r, "BusinessId"), BusinessName = HasColumn(r, "BusinessName") ? SN(r, "BusinessName") : null,
            QrCodeId = IN(r, "QrCodeId"), BillAmount = D(r, "BillAmount"), OriginalBillAmount = D(r, "OriginalBillAmount"),
            BillNumber = SN(r, "BillNumber"), BillImageUrl = SN(r, "BillImageUrl"), Points = I(r, "Points"), OriginalPoints = I(r, "OriginalPoints"),
            RewardRuleId = IN(r, "RewardRuleId"), PointsPerRupeeApplied = D(r, "PointsPerRupeeApplied"),
            CommissionPercentApplied = DN(r, "CommissionPercentApplied"), MerchantLiability = D(r, "MerchantLiability"),
            Status = S(r, "Status"), ClaimedAt = T(r, "ClaimedAt"), LockUntil = T(r, "LockUntil"), ActionDeadline = T(r, "ActionDeadline"),
            ActionedAt = TN(r, "ActionedAt"), ActionedByUserId = IN(r, "ActionedByUserId"), ActionReason = SN(r, "ActionReason"),
            AutoApprovedAt = TN(r, "AutoApprovedAt"), MerchantSettlementId = LN(r, "MerchantSettlementId"),
            DeviceId = SN(r, "DeviceId"), IpAddress = SN(r, "IpAddress"),
        };

        public async Task<RewardTransaction?> GetTxnAsync(long txnId)
        {
            await using var conn = await _db.OpenAsync();
            return await FirstAsync(conn, null, TxnSelect + " WHERE t.RewardTransactionId = @Id", MapTxn, ("@Id", txnId));
        }

        public async Task<RewardTransaction?> GetTxnByRefAsync(string txnRef)
        {
            await using var conn = await _db.OpenAsync();
            return await FirstAsync(conn, null, TxnSelect + " WHERE t.TxnRef = @R", MapTxn, ("@R", txnRef));
        }

        public async Task<List<RewardTransactionAction>> GetHistoryAsync(long txnId)
        {
            await using var conn = await _db.OpenAsync();
            return await ListAsync(conn, null, @"SELECT a.*, u.FullName AS ActorName FROM RewardTransactionActions a
                LEFT JOIN Users u ON u.UserId = a.ActorUserId WHERE a.RewardTransactionId = @T ORDER BY a.CreatedAt, a.ActionId",
                r => new RewardTransactionAction
                {
                    ActionId = L(r, "ActionId"), RewardTransactionId = L(r, "RewardTransactionId"), Action = S(r, "Action"),
                    OldBillAmount = DN(r, "OldBillAmount"), NewBillAmount = DN(r, "NewBillAmount"), OldPoints = IN(r, "OldPoints"),
                    NewPoints = IN(r, "NewPoints"), ActorUserId = IN(r, "ActorUserId"), ActorName = SN(r, "ActorName"),
                    ActorType = S(r, "ActorType"), Reason = SN(r, "Reason"), CreatedAt = T(r, "CreatedAt"),
                }, ("@T", txnId));
        }

        private static ClaimDto ToDto(RewardTransaction t, DateTime now, bool merchantView, ScratchCard? card)
        {
            var phone = t.CustomerPhone ?? "";
            return new ClaimDto
            {
                TxnRef = t.TxnRef, BusinessId = t.BusinessId, BusinessName = t.BusinessName ?? "", BillAmount = t.BillAmount,
                OriginalBillAmount = t.OriginalBillAmount, BillNumber = t.BillNumber, BillImageUrl = t.BillImageUrl,
                Points = t.Points, OriginalPoints = t.OriginalPoints, Status = t.Status, ClaimedAt = t.ClaimedAt,
                LockUntil = t.LockUntil, ActionDeadline = t.ActionDeadline,
                IsLocked = t.Status != ClaimStatus.RolledBack && t.LockUntil > now,
                CanMerchantAct = ClaimStatus.Actionable.Contains(t.Status) && t.ActionDeadline > now,
                ActionReason = t.ActionReason, ActionedAt = t.ActionedAt,
                CustomerName = merchantView ? t.CustomerName : null,
                CustomerPhoneMasked = merchantView && phone.Length >= 4 ? new string('•', Math.Max(0, phone.Length - 4)) + phone[^4..] : null,
                MerchantLiability = merchantView ? t.MerchantLiability : null,
                ScratchCard = card == null ? null : WalletService.ToCardDto(card),
            };
        }

        public async Task<ClaimDto?> GetCustomerClaimAsync(int userId, string txnRef)
        {
            await using var conn = await _db.OpenAsync();
            var t = await FirstAsync(conn, null, TxnSelect + " WHERE (t.TxnRef = @R OR t.RewardTransactionId = @Id) AND t.UserId = @U", MapTxn,
                ("@R", txnRef), ("@Id", NumericId(txnRef)), ("@U", userId));
            if (t == null) return null;
            var now = await NowAsync(conn, null);
            var card = await FirstAsync(conn, null, "SELECT s.*, NULL AS BusinessName FROM ScratchCards s WHERE s.RewardTransactionId = @T",
                WalletService.MapCard, ("@T", t.RewardTransactionId));
            var dto = ToDto(t, now, false, card);
            dto.History = (await GetHistoryAsync(t.RewardTransactionId)).Select(HistDto).ToList();
            return dto;
        }

        public async Task<PagedDto<ClaimDto>> ListCustomerClaimsAsync(int userId, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var now = await NowAsync(conn, null);
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*) FROM RewardTransactions WHERE UserId = @U", ("@U", userId)));
            var items = await ListAsync(conn, null, TxnSelect + $" WHERE t.UserId = @U ORDER BY t.ClaimedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                MapTxn, ("@U", userId));
            return new PagedDto<ClaimDto> { Items = items.Select(t => ToDto(t, now, false, null)).ToList(), Page = page, PageSize = pageSize, Total = total };
        }

        public async Task<PagedDto<ClaimDto>> ListMerchantClaimsAsync(int businessId, string? status, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var now = await NowAsync(conn, null);
            var where = " WHERE t.BusinessId = @B";
            var ps = new List<(string, object?)> { ("@B", businessId), ("@Now", now) };
            if (status == "ToReview") where += " AND t.Status IN ('Pending','Approved','Corrected') AND t.ActionDeadline > @Now";
            else if (!string.IsNullOrEmpty(status)) { where += " AND t.Status = @S"; ps.Add(("@S", status)); }
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*) FROM RewardTransactions t" + where, ps.ToArray()));
            var items = await ListAsync(conn, null, TxnSelect + where + $" ORDER BY t.ClaimedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                MapTxn, ps.ToArray());
            return new PagedDto<ClaimDto> { Items = items.Select(t => ToDto(t, now, true, null)).ToList(), Page = page, PageSize = pageSize, Total = total };
        }

        public async Task<ClaimDto?> GetMerchantClaimAsync(int businessId, string txnRef)
        {
            await using var conn = await _db.OpenAsync();
            var t = await FirstAsync(conn, null, TxnSelect + " WHERE (t.TxnRef = @R OR t.RewardTransactionId = @Id) AND t.BusinessId = @B", MapTxn,
                ("@R", txnRef), ("@Id", NumericId(txnRef)), ("@B", businessId));
            if (t == null) return null;
            var dto = ToDto(t, await NowAsync(conn, null), true, null);
            dto.History = (await GetHistoryAsync(t.RewardTransactionId)).Select(HistDto).ToList();
            return dto;
        }

        /// <summary>Notifications carry the numeric claim id (ReferenceId); the detail endpoints accept it as well as the CG-… reference.</summary>
        private static long NumericId(string s) => long.TryParse(s, out var id) && id > 0 ? id : -1;

        private static ClaimHistoryDto HistDto(RewardTransactionAction a) => new()
        {
            Action = a.Action, OldBillAmount = a.OldBillAmount, NewBillAmount = a.NewBillAmount, OldPoints = a.OldPoints,
            NewPoints = a.NewPoints, ActorType = a.ActorType, Reason = a.Reason, CreatedAt = a.CreatedAt,
        };

        // ═══════════════════════ merchant / admin actions ═══════════════════════

        public Task<RewardTransaction> ApproveAsync(string txnRef, ClaimActor actor, string? note) =>
            ChangeAsync(txnRef, actor, "Approved", null, note);

        public Task<RewardTransaction> CorrectAsync(string txnRef, ClaimActor actor, decimal correctBill, string reason) =>
            ChangeAsync(txnRef, actor, "Corrected", correctBill, reason);

        public Task<RewardTransaction> RollbackAsync(string txnRef, ClaimActor actor, string reason) =>
            ChangeAsync(txnRef, actor, "RolledBack", null, reason);

        private async Task<RewardTransaction> ChangeAsync(string txnRef, ClaimActor actor, string action, decimal? newBillIn, string? reason)
        {
            var cfg = await _settings.GetAsync();
            reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            if (action != "Approved" && reason == null) throw LoyaltyException.BadRequest("Please give a reason.");

            int oldPoints = 0, newPoints = 0; decimal oldBill = 0, newBill = 0; string? merchantNewStatus = null; decimal outstanding = 0;
            var txn = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var peek = await FirstAsync(conn, tx, "SELECT * FROM RewardTransactions WHERE TxnRef = @R", MapTxn, ("@R", txnRef))
                    ?? throw LoyaltyException.NotFound("Claim not found.");
                if (actor.BusinessScope.HasValue && peek.BusinessId != actor.BusinessScope.Value)
                    throw LoyaltyException.NotFound("Claim not found.");

                var acct = await LockMerchantAsync(conn, tx, peek.BusinessId);                       // 1. merchant
                var t = (await FirstAsync(conn, tx, TxnSelect + " WHERE t.RewardTransactionId = @Id FOR UPDATE OF t", MapTxn,
                    ("@Id", peek.RewardTransactionId)))!;                                               // 2. claim
                var now = await NowAsync(conn, tx);

                if (!ClaimStatus.Actionable.Contains(t.Status))
                    throw LoyaltyException.Conflict($"This claim is already {Label(t.Status)} and can't be changed.");
                if (t.ActionDeadline <= now)
                    throw LoyaltyException.Conflict("The review window for this claim has ended.");
                if (action == "Approved" && t.Status != ClaimStatus.Pending)
                    throw LoyaltyException.Conflict($"This claim is already {Label(t.Status)}.");

                oldPoints = t.Points; oldBill = t.BillAmount;

                if (action == "Approved")
                {
                    await ExecAsync(conn, tx, @"UPDATE RewardTransactions SET Status = 'Approved', ActionedAt = @Now, ActionedByUserId = @U, ActionReason = @R
                                                WHERE RewardTransactionId = @Id",
                        ("@Now", now), ("@U", actor.UserId), ("@R", reason), ("@Id", t.RewardTransactionId));
                    await AddClaimActionAsync(conn, tx, t.RewardTransactionId, "Approved", null, null, null, null, actor.UserId, actor.Type, reason, now);
                    newPoints = oldPoints; newBill = oldBill;
                    return t;
                }

                var wallet = await LockWalletAsync(conn, tx, t.UserId);                                  // 3. wallet
                var batch = await FirstAsync(conn, tx, "SELECT * FROM PointBatches WHERE SourceType = 'Purchase' AND SourceId = @T FOR UPDATE",
                    MapBatch, ("@T", t.RewardTransactionId))                                             // 4. batch
                    ?? throw new InvalidOperationException($"Point batch for claim {t.TxnRef} is missing.");
                if (batch.Status != BatchStatus.Locked)
                    throw LoyaltyException.Conflict("These points are no longer locked, so the claim can't be changed.");

                decimal newLiability;
                if (action == "Corrected")
                {
                    newBill = Math.Round(newBillIn!.Value, 2, MidpointRounding.AwayFromZero);
                    if (newBill <= 0 || newBill > MaxBillAmount) throw LoyaltyException.BadRequest("Enter the correct bill amount (₹0.01 – ₹10,00,000).");
                    if (newBill == t.BillAmount) throw LoyaltyException.BadRequest("The amount is the same as the current one.");
                    int? cap = null;
                    if (t.RewardRuleId.HasValue)
                        cap = await ScalarAsync(conn, tx, "SELECT MaxPointsPerClaim FROM RewardRules WHERE RewardRuleId = @R", ("@R", t.RewardRuleId)) is { } c ? Convert.ToInt32(c) : null;
                    newPoints = CalcPoints(newBill, t.PointsPerRupeeApplied, cap);
                    if (newPoints <= 0) throw LoyaltyException.BadRequest("That amount earns no points — use Rollback instead.");
                    newLiability = CalcLiability(newBill, newPoints, t.CommissionPercentApplied, cfg.PointValueInRupees);

                    var delta = newPoints - oldPoints;
                    await ExecAsync(conn, tx, "UPDATE PointBatches SET PointsEarned = @P, PointsRemaining = @P WHERE PointBatchId = @Id",
                        ("@P", newPoints), ("@Id", batch.PointBatchId));
                    if (delta != 0)
                        await ApplyWalletAsync(conn, tx, wallet, 0, delta, "Correction", delta, batch.PointBatchId, "RewardTransaction", t.RewardTransactionId,
                            $"{t.BusinessName} corrected the bill ₹{oldBill:N2} → ₹{newBill:N2}",
                            earned: Math.Max(0, delta), reversed: Math.Max(0, -delta));
                }
                else // RolledBack
                {
                    newBill = t.BillAmount; newPoints = 0; newLiability = 0;
                    await ExecAsync(conn, tx, "UPDATE PointBatches SET PointsRemaining = 0, Status = 'Reversed' WHERE PointBatchId = @Id",
                        ("@Id", batch.PointBatchId));
                    if (oldPoints > 0)
                        await ApplyWalletAsync(conn, tx, wallet, 0, -oldPoints, "Reversal", -oldPoints, batch.PointBatchId, "RewardTransaction",
                            t.RewardTransactionId, $"{t.BusinessName} rolled back claim {t.TxnRef}", reversed: oldPoints);
                    await ReverseScratchCardAsync(conn, tx, wallet, t, now);
                }

                await ExecAsync(conn, tx, @"UPDATE RewardTransactions SET Status = @S, BillAmount = @Bill, Points = @P, MerchantLiability = @L,
                                            ActionedAt = @Now, ActionedByUserId = @U, ActionReason = @R WHERE RewardTransactionId = @Id",
                    ("@S", action), ("@Bill", newBill), ("@P", newPoints), ("@L", newLiability), ("@Now", now), ("@U", actor.UserId),
                    ("@R", reason), ("@Id", t.RewardTransactionId));

                if (acct != null)
                {
                    await ApplyDuesAsync(conn, tx, acct, newLiability - t.MerchantLiability, action == "Corrected" ? "Correction" : "Rollback",
                        "RewardTransaction", t.RewardTransactionId, $"Claim {t.TxnRef} {Label(action)}", now);
                    merchantNewStatus = await EvaluateMerchantStatusAsync(conn, tx, acct, now, actor.UserId, "DuesReduced");
                    outstanding = acct.OutstandingAmount;
                }
                await AddClaimActionAsync(conn, tx, t.RewardTransactionId, action, oldBill, newBill, oldPoints, newPoints, actor.UserId, actor.Type, reason, now);
                return t;
            });

            // tell the customer (PDF p.8: customer gets notification / explanation)
            var biz = txn.BusinessName ?? "The merchant";
            if (action == "Corrected")
                await _notify.NotifyAsync(txn.UserId, "Your reward points were corrected",
                    $"{biz} corrected the bill from ₹{oldBill:N2} to ₹{newBill:N2}. Points: {oldPoints:N0} → {newPoints:N0}" +
                    (newPoints < oldPoints ? $" ({oldPoints - newPoints:N0} reversed)." : ".") + (reason != null ? $" Reason: {reason}" : ""),
                    "PointsCorrected", "RewardTransaction", RefId(txn.RewardTransactionId));
            else if (action == "RolledBack")
                await _notify.NotifyAsync(txn.UserId, "A reward claim was rolled back",
                    $"{biz} rolled back claim {txn.TxnRef}: {oldPoints:N0} points reversed." + (reason != null ? $" Reason: {reason}" : ""),
                    "PointsReversed", "RewardTransaction", RefId(txn.RewardTransactionId));
            if (merchantNewStatus == MerchantStatus.Active)
            {
                var owner = await OwnerOfAsync(txn.BusinessId);
                await _notify.NotifyAsync(owner, "Rewards resumed", $"Your dues are back within limits (₹{outstanding:N2}). Customers can earn rewards again.",
                    "MerchantReactivated", "Business", txn.BusinessId);
            }
            return (await GetTxnAsync(txn.RewardTransactionId))!;
        }

        /// <summary>Rollback also takes back the claim's scratch-card bonus while it is still locked.</summary>
        private static async Task ReverseScratchCardAsync(MySqlConnection conn, MySqlTransaction tx, Wallet wallet, RewardTransaction t, DateTime now)
        {
            var card = await FirstAsync(conn, tx, "SELECT s.*, NULL AS BusinessName FROM ScratchCards s WHERE s.RewardTransactionId = @T FOR UPDATE",
                WalletService.MapCard, ("@T", t.RewardTransactionId));
            if (card == null || card.Status is "Cancelled" or "Expired") return;
            if (card.Status == "Scratched")
            {
                var bonusBatchId = await ScalarAsync(conn, tx, "SELECT PointBatchId FROM ScratchCards WHERE ScratchCardId = @S", ("@S", card.ScratchCardId));
                if (bonusBatchId != null)
                {
                    var b = await FirstAsync(conn, tx, "SELECT * FROM PointBatches WHERE PointBatchId = @B FOR UPDATE", MapBatch, ("@B", Convert.ToInt64(bonusBatchId)));
                    if (b != null && b.Status == BatchStatus.Locked && b.PointsRemaining > 0)
                    {
                        await ExecAsync(conn, tx, "UPDATE PointBatches SET PointsRemaining = 0, Status = 'Reversed' WHERE PointBatchId = @B", ("@B", b.PointBatchId));
                        await ApplyWalletAsync(conn, tx, wallet, 0, -b.PointsRemaining, "Reversal", -b.PointsRemaining, b.PointBatchId, "ScratchCard",
                            card.ScratchCardId, $"Scratch-card bonus reversed with claim {t.TxnRef}", reversed: b.PointsRemaining);
                    }
                }
            }
            await ExecAsync(conn, tx, "UPDATE ScratchCards SET Status = 'Cancelled' WHERE ScratchCardId = @S", ("@S", card.ScratchCardId));
        }

        private async Task<int> OwnerOfAsync(int businessId)
        {
            await using var conn = await _db.OpenAsync();
            return Convert.ToInt32(await ScalarAsync(conn, null, "SELECT OwnerUserId FROM Businesses WHERE BusinessId = @B", ("@B", businessId)) ?? 0);
        }

        public static string Label(string status) => status switch
        {
            "AutoApproved" => "auto-approved",
            "RolledBack" => "rolled back",
            _ => status.ToLowerInvariant(),
        };

        public static string Money(decimal v) => "₹" + v.ToString("#,##0.##", CultureInfo.GetCultureInfo("en-IN"));
    }
}

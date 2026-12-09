using System.Security.Cryptography;
using Connect_Guru.DTOs.Loyalty;
using Connect_Guru.Models.Loyalty;
using MySql.Data.MySqlClient;
using static Connect_Guru.Services.Loyalty.LoyaltyDb;
using static Connect_Guru.Services.Loyalty.LoyaltyLedger;

namespace Connect_Guru.Services.Loyalty
{
    /// <summary>
    /// Merchant side of the loyalty programme (PDF p.5, p.9): enrolment, QR codes, outstanding dues,
    /// amount/date limits, app-only settlement through Razorpay, statement and reports.
    /// </summary>
    public class MerchantService
    {
        private readonly LoyaltyDb _db;
        private readonly LoyaltySettingsService _settings;
        private readonly RazorpayService _razorpay;
        private readonly NotificationService _notify;
        private readonly ILogger<MerchantService> _logger;

        public MerchantService(LoyaltyDb db, LoyaltySettingsService settings, RazorpayService razorpay,
            NotificationService notify, ILogger<MerchantService> logger)
        {
            _db = db; _settings = settings; _razorpay = razorpay; _notify = notify; _logger = logger;
        }

        public static string NewQrToken() =>
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

        public async Task<MerchantLoyaltyAccount?> GetAccountAsync(int businessId)
        {
            await using var conn = await _db.OpenAsync();
            return await FirstAsync(conn, null, MerchantSelect + " WHERE a.BusinessId = @B", MapMerchant, ("@B", businessId));
        }

        public static string StatusMessage(MerchantLoyaltyAccount a) => a.LoyaltyStatus switch
        {
            MerchantStatus.Suspended => "Rewards are suspended by Connect Guru. Please contact support.",
            MerchantStatus.Inactive when a.InactiveReason == "AmountLimit" => $"Outstanding dues reached your ₹{a.AmountLimit:N0} limit. Settle in the app to resume rewards.",
            MerchantStatus.Inactive when a.InactiveReason == "DateLimit" => $"Dues are older than your {a.SettlementCycleDays}-day settlement cycle. Settle in the app to resume rewards.",
            MerchantStatus.Inactive => "Rewards are paused. Settle your dues in the app to resume.",
            _ when !a.IsEnrolled => "Your business is not enrolled in Connect Guru rewards.",
            _ => a.OutstandingAmount > 0 ? $"Active — ₹{a.RoomLeft:N2} room left before your limit." : "Active — no dues outstanding.",
        };

        public async Task<MerchantAccountDto> GetAccountDtoAsync(int businessId)
        {
            var cfg = await _settings.GetAsync();
            await using var conn = await _db.OpenAsync();
            var a = await FirstAsync(conn, null, MerchantSelect + " WHERE a.BusinessId = @B", MapMerchant, ("@B", businessId))
                ?? throw LoyaltyException.NotFound("Your business is not enrolled in Connect Guru rewards yet. Please contact Connect Guru.");
            var now = await NowAsync(conn, null);
            var rule = await ClaimService.ResolveRuleAsync(conn, null, businessId, now);
            var pending = Convert.ToInt32(await ScalarAsync(conn, null, @"SELECT COUNT(*) FROM RewardTransactions
                WHERE BusinessId = @B AND Status IN ('Pending','Approved','Corrected') AND ActionDeadline > @Now", ("@B", businessId), ("@Now", now)));
            return new MerchantAccountDto
            {
                BusinessId = a.BusinessId, BusinessName = a.BusinessName, LoyaltyStatus = a.IsEnrolled ? a.LoyaltyStatus : "NotEnrolled",
                InactiveReason = a.InactiveReason, StatusMessage = StatusMessage(a), OutstandingAmount = a.OutstandingAmount,
                AmountLimit = a.AmountLimit, RoomLeft = a.RoomLeft, SettlementCycleDays = a.SettlementCycleDays,
                OutstandingSince = a.OutstandingSince, DueBy = a.DueBy, LastSettledAt = a.LastSettledAt, PendingReviewCount = pending,
                PointsPer100Rupees = rule == null ? 0 : Math.Round(rule.PointsPerRupee * 100m, 2), CommissionPercent = rule?.CommissionPercent,
                ActionWindowHours = cfg.EffectiveActionHours,
            };
        }

        // ═══════════════════════ admin: onboarding & controls ═══════════════════════

        public async Task EnrollAsync(int businessId, decimal? amountLimit, int? cycleDays, int adminUserId, string? ip)
        {
            var cfg = await _settings.GetAsync();
            var limit = amountLimit ?? cfg.DefaultMerchantAmountLimit;
            var days = cycleDays ?? cfg.DefaultSettlementCycleDays;
            ValidateLimits(limit, days);
            int owner = 0; string name = "";
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                var biz = await FirstAsync(conn, tx, "SELECT BusinessName, OwnerUserId, Status FROM Businesses WHERE BusinessId = @B",
                    r => new { Name = S(r, "BusinessName"), Owner = I(r, "OwnerUserId"), Status = S(r, "Status") }, ("@B", businessId))
                    ?? throw LoyaltyException.NotFound("Company not found.");
                if (!string.Equals(biz.Status, "Approved", StringComparison.OrdinalIgnoreCase))
                    throw LoyaltyException.Conflict("Only approved companies can join the rewards programme.");
                owner = biz.Owner; name = biz.Name;

                var existing = await LockMerchantAsync(conn, tx, businessId);
                if (existing is { IsEnrolled: true }) throw LoyaltyException.Conflict($"{biz.Name} is already enrolled.");
                if (existing == null)
                    await ExecAsync(conn, tx, "INSERT INTO MerchantLoyaltyAccounts (BusinessId, IsEnrolled, AmountLimit, SettlementCycleDays) VALUES (@B, 1, @L, @D)",
                        ("@B", businessId), ("@L", limit), ("@D", days));
                else
                    await ExecAsync(conn, tx, "UPDATE MerchantLoyaltyAccounts SET IsEnrolled = 1, AmountLimit = @L, SettlementCycleDays = @D WHERE BusinessId = @B",
                        ("@B", businessId), ("@L", limit), ("@D", days));

                if (await ScalarAsync(conn, tx, "SELECT 1 FROM MerchantQrCodes WHERE BusinessId = @B AND IsActive = 1 LIMIT 1", ("@B", businessId)) == null)
                    await ExecAsync(conn, tx, "INSERT INTO MerchantQrCodes (BusinessId, QrToken, Label) VALUES (@B, @T, 'Main counter')",
                        ("@B", businessId), ("@T", NewQrToken()));
                await AuditAsync(conn, tx, adminUserId, "Admin", "Merchant.Enroll", "Business", businessId.ToString(), null,
                    new { amountLimit = limit, settlementCycleDays = days }, ip);
            });
            await _notify.NotifyAsync(owner, "You're on Connect Guru rewards 🎉",
                $"{name} can now reward customers. Print your QR from the Rewards section of the app.", "MerchantEnrolled", "Business", businessId);
        }

        private static void ValidateLimits(decimal limit, int days)
        {
            if (limit < 0 || limit > 100_000_000) throw LoyaltyException.BadRequest("Amount limit must be between ₹0 and ₹10,00,00,000.");
            if (days is < 1 or > 365) throw LoyaltyException.BadRequest("Settlement cycle must be between 1 and 365 days.");
        }

        public async Task UpdateLimitsAsync(int businessId, decimal amountLimit, int cycleDays, int adminUserId, string? ip)
        {
            ValidateLimits(amountLimit, cycleDays);
            string? newStatus = null; int owner = 0;
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                var a = await LockMerchantAsync(conn, tx, businessId) ?? throw LoyaltyException.NotFound("This company is not enrolled.");
                var now = await NowAsync(conn, tx);
                var old = new { a.AmountLimit, a.SettlementCycleDays };
                a.AmountLimit = amountLimit; a.SettlementCycleDays = cycleDays;
                await ExecAsync(conn, tx, "UPDATE MerchantLoyaltyAccounts SET AmountLimit = @L, SettlementCycleDays = @D WHERE BusinessId = @B",
                    ("@L", amountLimit), ("@D", cycleDays), ("@B", businessId));
                newStatus = await EvaluateMerchantStatusAsync(conn, tx, a, now, adminUserId, "LimitChanged");
                owner = a.OwnerUserId;
                await AuditAsync(conn, tx, adminUserId, "Admin", "Merchant.LimitChange", "Business", businessId.ToString(), old,
                    new { AmountLimit = amountLimit, SettlementCycleDays = cycleDays }, ip);
            });
            await NotifyStatusAsync(owner, newStatus, businessId);
        }

        /// <summary>Admin suspend (manual) or lift the suspension (limits are then re-checked).</summary>
        public async Task SetSuspendedAsync(int businessId, bool suspend, string? reason, int adminUserId, string? ip)
        {
            string? newStatus = null; int owner = 0;
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                var a = await LockMerchantAsync(conn, tx, businessId) ?? throw LoyaltyException.NotFound("This company is not enrolled.");
                var now = await NowAsync(conn, tx);
                owner = a.OwnerUserId;
                if (suspend)
                {
                    if (a.LoyaltyStatus == MerchantStatus.Suspended) throw LoyaltyException.Conflict("Already suspended.");
                    await ExecAsync(conn, tx, "UPDATE MerchantLoyaltyAccounts SET LoyaltyStatus = 'Suspended', InactiveReason = 'Admin', InactiveSince = @Now WHERE BusinessId = @B",
                        ("@Now", now), ("@B", businessId));
                    await ExecAsync(conn, tx, @"INSERT INTO MerchantStatusHistory (BusinessId, OldStatus, NewStatus, Reason, OutstandingAtChange, ActorUserId, CreatedAt)
                                                VALUES (@B, @O, 'Suspended', 'Admin', @Amt, @U, @Now)",
                        ("@B", businessId), ("@O", a.LoyaltyStatus), ("@Amt", a.OutstandingAmount), ("@U", adminUserId), ("@Now", now));
                    newStatus = MerchantStatus.Suspended;
                }
                else
                {
                    if (a.LoyaltyStatus != MerchantStatus.Suspended) throw LoyaltyException.Conflict("This merchant is not suspended.");
                    // step 1: Suspended → Inactive (recorded), step 2: normal limit check decides Active / Inactive
                    await ExecAsync(conn, tx, "UPDATE MerchantLoyaltyAccounts SET LoyaltyStatus = 'Inactive', InactiveReason = 'Admin' WHERE BusinessId = @B", ("@B", businessId));
                    await ExecAsync(conn, tx, @"INSERT INTO MerchantStatusHistory (BusinessId, OldStatus, NewStatus, Reason, OutstandingAtChange, ActorUserId, CreatedAt)
                                                VALUES (@B, 'Suspended', 'Inactive', 'Admin', @Amt, @U, @Now)",
                        ("@B", businessId), ("@Amt", a.OutstandingAmount), ("@U", adminUserId), ("@Now", now));
                    a.LoyaltyStatus = MerchantStatus.Inactive; a.InactiveReason = "Admin";
                    newStatus = await EvaluateMerchantStatusAsync(conn, tx, a, now, adminUserId, "Admin") ?? a.LoyaltyStatus;
                }
                await AuditAsync(conn, tx, adminUserId, "Admin", suspend ? "Merchant.Suspend" : "Merchant.Unsuspend", "Business", businessId.ToString(),
                    null, new { reason }, ip);
            });
            await NotifyStatusAsync(owner, newStatus, businessId, reason);
        }

        public async Task UnenrollAsync(int businessId, int adminUserId, string? ip)
        {
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                var a = await LockMerchantAsync(conn, tx, businessId) ?? throw LoyaltyException.NotFound("This company is not enrolled.");
                if (a.OutstandingAmount > 0) throw LoyaltyException.Conflict($"{a.BusinessName} still owes ₹{a.OutstandingAmount:N2}. It must settle before leaving the programme.");
                await ExecAsync(conn, tx, "UPDATE MerchantLoyaltyAccounts SET IsEnrolled = 0 WHERE BusinessId = @B", ("@B", businessId));
                await ExecAsync(conn, tx, "UPDATE MerchantQrCodes SET IsActive = 0, RevokedAt = NOW() WHERE BusinessId = @B AND IsActive = 1", ("@B", businessId));
                await AuditAsync(conn, tx, adminUserId, "Admin", "Merchant.Unenroll", "Business", businessId.ToString(), null, null, ip);
            });
        }

        private async Task NotifyStatusAsync(int owner, string? newStatus, int businessId, string? reason = null)
        {
            if (owner <= 0 || newStatus == null) return;
            var (title, msg) = newStatus switch
            {
                MerchantStatus.Active => ("Rewards active", "Customers can earn Connect Guru rewards at your business again."),
                MerchantStatus.Suspended => ("Rewards suspended", "Connect Guru has suspended rewards at your business." + (string.IsNullOrWhiteSpace(reason) ? "" : $" Reason: {reason}")),
                _ => ("Rewards paused — settlement due", "Your dues reached a limit. Settle them in the app to resume rewards."),
            };
            await _notify.NotifyAsync(owner, title, msg, newStatus == MerchantStatus.Active ? "MerchantReactivated" : "MerchantInactive", "Business", businessId);
        }

        // ═══════════════════════ QR codes ═══════════════════════

        public static QrCodeDto ToQrDto(MerchantQrCode q) => new()
        {
            QrCodeId = q.QrCodeId, Label = q.Label, QrToken = q.QrToken, QrPayload = ClaimService.QrPayload(q.QrToken),
            IsActive = q.IsActive, CreatedAt = q.CreatedAt,
        };

        public static MerchantQrCode MapQr(MySqlDataReader r) => new()
        {
            QrCodeId = I(r, "QrCodeId"), BusinessId = I(r, "BusinessId"), QrToken = S(r, "QrToken"), Label = SN(r, "Label"),
            IsActive = B(r, "IsActive"), CreatedAt = T(r, "CreatedAt"), RevokedAt = TN(r, "RevokedAt"),
        };

        public async Task<List<MerchantQrCode>> GetQrCodesAsync(int businessId, bool includeRevoked = false)
        {
            await using var conn = await _db.OpenAsync();
            return await ListAsync(conn, null, "SELECT * FROM MerchantQrCodes WHERE BusinessId = @B" + (includeRevoked ? "" : " AND IsActive = 1") +
                " ORDER BY IsActive DESC, QrCodeId", MapQr, ("@B", businessId));
        }

        public async Task<MerchantQrCode> CreateQrAsync(int businessId, string? label, int actorUserId, string actorRole, string? ip)
        {
            label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
            if (label is { Length: > 100 }) throw LoyaltyException.BadRequest("Label can be at most 100 characters.");
            var id = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var a = await LockMerchantAsync(conn, tx, businessId);
                if (a is not { IsEnrolled: true }) throw LoyaltyException.Conflict("This business is not enrolled in Connect Guru rewards.");
                var active = Convert.ToInt32(await ScalarAsync(conn, tx, "SELECT COUNT(*) FROM MerchantQrCodes WHERE BusinessId = @B AND IsActive = 1", ("@B", businessId)));
                if (active >= 20) throw LoyaltyException.Conflict("A business can have at most 20 active QR codes.");
                var newId = await InsertAsync(conn, tx, "INSERT INTO MerchantQrCodes (BusinessId, QrToken, Label) VALUES (@B, @T, @L)",
                    ("@B", businessId), ("@T", NewQrToken()), ("@L", label ?? $"Counter {active + 1}"));
                await AuditAsync(conn, tx, actorUserId, actorRole, "Merchant.QrCreate", "Business", businessId.ToString(), null, new { qrCodeId = newId, label }, ip);
                return newId;
            });
            return (await GetQrCodesAsync(businessId)).First(q => q.QrCodeId == id);
        }

        public async Task RevokeQrAsync(int businessId, int qrCodeId, int actorUserId, string actorRole, string? ip)
        {
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                if (await ExecAsync(conn, tx, "UPDATE MerchantQrCodes SET IsActive = 0, RevokedAt = NOW() WHERE QrCodeId = @Q AND BusinessId = @B AND IsActive = 1",
                        ("@Q", qrCodeId), ("@B", businessId)) == 0)
                    throw LoyaltyException.NotFound("QR code not found.");
                await AuditAsync(conn, tx, actorUserId, actorRole, "Merchant.QrRevoke", "Business", businessId.ToString(), null, new { qrCodeId }, ip);
            });
        }

        // ═══════════════════════ settlement (app-only, PDF p.5) ═══════════════════════

        public async Task<SettlementOrderDto> CreateSettlementAsync(int businessId, int ownerUserId)
        {
            // snapshot what is owed now; the Razorpay order is created outside the DB transaction
            MerchantLoyaltyAccount a; DateTime now; int count; DateTime? from;
            await using (var conn = await _db.OpenAsync())
            {
                a = await FirstAsync(conn, null, MerchantSelect + " WHERE a.BusinessId = @B", MapMerchant, ("@B", businessId))
                    ?? throw LoyaltyException.NotFound("Your business is not enrolled in Connect Guru rewards.");
                now = await NowAsync(conn, null);
                if (a.OutstandingAmount < 1m) throw LoyaltyException.Conflict(a.OutstandingAmount <= 0 ? "Nothing to settle — you have no dues." : "Dues below ₹1 are settled with your next payment.");
                count = Convert.ToInt32(await ScalarAsync(conn, null, @"SELECT COUNT(*) FROM RewardTransactions WHERE BusinessId = @B AND MerchantSettlementId IS NULL
                    AND MerchantLiability > 0 AND Status <> 'RolledBack' AND ClaimedAt <= @Now", ("@B", businessId), ("@Now", now)));
                from = a.OutstandingSince;
            }

            var amount = Math.Round(a.OutstandingAmount, 2);

            // re-tapping "Pay" reuses the open order for the same amount instead of creating a second payable order
            await using (var conn = await _db.OpenAsync())
            {
                var open = await FirstAsync(conn, null, @"SELECT * FROM MerchantSettlements WHERE BusinessId = @B AND Status = 'Created'
                    AND Amount = @A AND CreatedAt >= @Since ORDER BY CreatedAt DESC LIMIT 1", MapSettlement,
                    ("@B", businessId), ("@A", amount), ("@Since", now.AddMinutes(-30)));
                if (open?.GatewayOrderId != null)
                    return new SettlementOrderDto
                    {
                        SettlementRef = open.SettlementRef, RazorpayOrderId = open.GatewayOrderId, RazorpayKeyId = _razorpay.PublicKeyId,
                        Amount = open.Amount, AmountInPaise = (long)Math.Round(open.Amount * 100m, MidpointRounding.AwayFromZero),
                        Currency = "INR", TransactionCount = open.TransactionCount,
                    };
            }

            var settlementRef = NewRef("ST", now);
            RazorpayOrderResult order;
            try { order = await _razorpay.CreateOrderAsync(amount, settlementRef); }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning(ex, "Razorpay order creation failed for settlement of BusinessId={BusinessId}.", businessId);
                throw new LoyaltyException(502, "The payment gateway is busy right now. Please try again in a minute.");
            }

            await using (var conn = await _db.OpenAsync())
            {
                await ExecAsync(conn, null, @"INSERT INTO MerchantSettlements (SettlementRef, BusinessId, Amount, TransactionCount, PeriodFrom, PeriodTo, Status, GatewayOrderId)
                                              VALUES (@R, @B, @A, @C, @F, @T, 'Created', @O)",
                    ("@R", settlementRef), ("@B", businessId), ("@A", amount), ("@C", count), ("@F", from), ("@T", now), ("@O", order.OrderId));
            }
            return new SettlementOrderDto
            {
                SettlementRef = settlementRef, RazorpayOrderId = order.OrderId, RazorpayKeyId = _razorpay.PublicKeyId, Amount = amount,
                AmountInPaise = order.AmountInPaise, Currency = order.Currency, TransactionCount = count,
            };
        }

        /// <summary>Verifies the Razorpay signature, books the payment against the dues and reactivates the merchant (idempotent).</summary>
        public async Task<SettlementDto> VerifySettlementAsync(int businessId, VerifySettlementRequestDto dto)
        {
            string? newStatus = null; int owner = 0; decimal paid = 0;
            var settlementId = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var a = await LockMerchantAsync(conn, tx, businessId) ?? throw LoyaltyException.NotFound("Your business is not enrolled.");
                var s = await FirstAsync(conn, tx, "SELECT * FROM MerchantSettlements WHERE GatewayOrderId = @O AND BusinessId = @B FOR UPDATE",
                    MapSettlement, ("@O", dto.RazorpayOrderId), ("@B", businessId)) ?? throw LoyaltyException.NotFound("Settlement order not found.");
                if (s.Status == SettlementStatus.Paid) return s.MerchantSettlementId;          // already processed — idempotent
                if (s.Status != SettlementStatus.Created) throw LoyaltyException.Conflict($"This settlement is already {s.Status.ToLowerInvariant()}.");

                if (!_razorpay.VerifySignature(dto.RazorpayOrderId, dto.RazorpayPaymentId, dto.RazorpaySignature))
                {
                    await ExecAsync(conn, tx, "UPDATE MerchantSettlements SET Status = 'Failed', GatewayPaymentId = @P, GatewaySignature = @S WHERE MerchantSettlementId = @Id",
                        ("@P", dto.RazorpayPaymentId), ("@S", dto.RazorpaySignature), ("@Id", s.MerchantSettlementId));
                    return -s.MerchantSettlementId;   // signal failure after commit
                }

                var now = await NowAsync(conn, tx);
                await ExecAsync(conn, tx, @"UPDATE MerchantSettlements SET Status = 'Paid', GatewayPaymentId = @P, GatewaySignature = @S, PaidAt = @Now
                                            WHERE MerchantSettlementId = @Id",
                    ("@P", dto.RazorpayPaymentId), ("@S", dto.RazorpaySignature), ("@Now", now), ("@Id", s.MerchantSettlementId));
                await ExecAsync(conn, tx, @"UPDATE RewardTransactions SET MerchantSettlementId = @Id
                    WHERE BusinessId = @B AND MerchantSettlementId IS NULL AND MerchantLiability > 0 AND Status <> 'RolledBack' AND ClaimedAt <= @To",
                    ("@Id", s.MerchantSettlementId), ("@B", businessId), ("@To", s.PeriodTo ?? now));
                await ApplyDuesAsync(conn, tx, a, -s.Amount, "Settlement", "MerchantSettlement", s.MerchantSettlementId,
                    $"Settlement {s.SettlementRef} via Razorpay", now);
                await ExecAsync(conn, tx, "UPDATE MerchantLoyaltyAccounts SET LastSettledAt = @Now WHERE BusinessId = @B", ("@Now", now), ("@B", businessId));
                newStatus = await EvaluateMerchantStatusAsync(conn, tx, a, now, a.OwnerUserId, "Settled");
                owner = a.OwnerUserId; paid = s.Amount;
                return s.MerchantSettlementId;
            });

            if (settlementId < 0) throw LoyaltyException.BadRequest("Payment verification failed.");
            if (owner > 0)
            {
                await _notify.NotifyAsync(owner, "Settlement received ✅", $"₹{paid:N2} paid to Connect Guru. Thank you!", "Settlement", "MerchantSettlement", RefId(settlementId));
                await NotifyStatusAsync(owner, newStatus == MerchantStatus.Active ? newStatus : null, businessId);
            }
            return (await GetSettlementsAsync(businessId, settlementId)).First();
        }

        public async Task FailSettlementAsync(int businessId, string orderId)
        {
            await using var conn = await _db.OpenAsync();
            await ExecAsync(conn, null, "UPDATE MerchantSettlements SET Status = 'Failed' WHERE GatewayOrderId = @O AND BusinessId = @B AND Status = 'Created'",
                ("@O", orderId), ("@B", businessId));
        }

        public static MerchantSettlement MapSettlement(MySqlDataReader r) => new()
        {
            MerchantSettlementId = L(r, "MerchantSettlementId"), SettlementRef = S(r, "SettlementRef"), BusinessId = I(r, "BusinessId"),
            BusinessName = HasColumn(r, "BusinessName") ? SN(r, "BusinessName") : null, Amount = D(r, "Amount"),
            TransactionCount = I(r, "TransactionCount"), PeriodFrom = TN(r, "PeriodFrom"), PeriodTo = TN(r, "PeriodTo"), Status = S(r, "Status"),
            PaymentGateway = S(r, "PaymentGateway"), GatewayOrderId = SN(r, "GatewayOrderId"), GatewayPaymentId = SN(r, "GatewayPaymentId"),
            PaidAt = TN(r, "PaidAt"), CreatedAt = T(r, "CreatedAt"),
        };

        public static SettlementDto ToDto(MerchantSettlement s) => new()
        {
            SettlementRef = s.SettlementRef, Amount = s.Amount, TransactionCount = s.TransactionCount, Status = s.Status,
            RazorpayOrderId = s.GatewayOrderId, RazorpayPaymentId = s.GatewayPaymentId, PeriodFrom = s.PeriodFrom, PeriodTo = s.PeriodTo,
            PaidAt = s.PaidAt, CreatedAt = s.CreatedAt,
        };

        public async Task<List<SettlementDto>> GetSettlementsAsync(int businessId, long? onlyId = null)
        {
            await using var conn = await _db.OpenAsync();
            return (await ListAsync(conn, null, "SELECT * FROM MerchantSettlements WHERE BusinessId = @B" + (onlyId.HasValue ? " AND MerchantSettlementId = @Id" : "") +
                " ORDER BY CreatedAt DESC LIMIT 200", MapSettlement, ("@B", businessId), ("@Id", onlyId))).Select(ToDto).ToList();
        }

        public async Task<PagedDto<MerchantLedgerDto>> GetLedgerAsync(int businessId, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*) FROM MerchantLedger WHERE BusinessId = @B", ("@B", businessId)));
            var items = await ListAsync(conn, null, $@"SELECT l.*, t.TxnRef, s.SettlementRef FROM MerchantLedger l
                LEFT JOIN RewardTransactions t ON l.ReferenceType = 'RewardTransaction' AND t.RewardTransactionId = l.ReferenceId
                LEFT JOIN MerchantSettlements s ON l.ReferenceType = 'MerchantSettlement' AND s.MerchantSettlementId = l.ReferenceId
                WHERE l.BusinessId = @B ORDER BY l.CreatedAt DESC, l.MerchantLedgerId DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                r => new MerchantLedgerDto
                {
                    EntryType = S(r, "EntryType"), Amount = D(r, "Amount"), BalanceAfter = D(r, "BalanceAfter"),
                    Reference = SN(r, "TxnRef") ?? SN(r, "SettlementRef"), Note = SN(r, "Note"), CreatedAt = T(r, "CreatedAt"),
                }, ("@B", businessId));
            return new PagedDto<MerchantLedgerDto> { Items = items, Page = page, PageSize = pageSize, Total = total };
        }

        public async Task<MerchantReportDto> GetReportAsync(int businessId, int days)
        {
            days = Math.Clamp(days, 1, 365);
            await using var conn = await _db.OpenAsync();
            var now = await NowAsync(conn, null);
            var since = now.Date.AddDays(-(days - 1));
            var rep = new MerchantReportDto { Days = days };
            await ListAsync(conn, null, @"SELECT COUNT(*) AS Claims, COUNT(DISTINCT UserId) AS Customers,
                    COALESCE(SUM(CASE WHEN Status <> 'RolledBack' THEN BillAmount END), 0) AS Bill,
                    COALESCE(SUM(Points), 0) AS Pts, COALESCE(SUM(MerchantLiability), 0) AS Dues,
                    SUM(Status = 'Corrected') AS Corr, SUM(Status = 'RolledBack') AS Rb,
                    SUM(Status IN ('Pending','Approved','Corrected') AND ActionDeadline > @Now) AS Pend
                FROM RewardTransactions WHERE BusinessId = @B AND ClaimedAt >= @Since",
                r => { rep.Claims = I(r, "Claims"); rep.UniqueCustomers = I(r, "Customers"); rep.BillTotal = D(r, "Bill"); rep.PointsIssued = I(r, "Pts");
                       rep.DuesAdded = D(r, "Dues"); rep.Corrected = I(r, "Corr"); rep.RolledBack = I(r, "Rb"); rep.PendingReview = I(r, "Pend"); return 0; },
                ("@B", businessId), ("@Since", since), ("@Now", now));
            rep.RepeatCustomers = Convert.ToInt32(await ScalarAsync(conn, null, @"SELECT COUNT(*) FROM (SELECT UserId FROM RewardTransactions
                WHERE BusinessId = @B AND ClaimedAt >= @Since AND Status <> 'RolledBack' GROUP BY UserId HAVING COUNT(*) > 1) x", ("@B", businessId), ("@Since", since)));
            var daily = await ListAsync(conn, null, @"SELECT DATE(ClaimedAt) AS D, COUNT(*) AS C, COALESCE(SUM(CASE WHEN Status <> 'RolledBack' THEN BillAmount END), 0) AS Bill,
                    COALESCE(SUM(Points), 0) AS Pts FROM RewardTransactions WHERE BusinessId = @B AND ClaimedAt >= @Since GROUP BY DATE(ClaimedAt)",
                r => (T(r, "D").Date, I(r, "C"), D(r, "Bill"), I(r, "Pts")), ("@B", businessId), ("@Since", since));
            var map = daily.ToDictionary(x => x.Item1);
            for (var d = since; d <= now.Date; d = d.AddDays(1))
            {
                map.TryGetValue(d, out var x);
                rep.Daily.Add(new MerchantDailyDto { Date = d.ToString("yyyy-MM-dd"), Claims = x.Item2, BillTotal = x.Item3, Points = x.Item4 });
            }
            return rep;
        }
    }
}

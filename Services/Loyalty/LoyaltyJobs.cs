using Connect_Guru.Models.Loyalty;
using static Connect_Guru.Services.Loyalty.LoyaltyDb;
using static Connect_Guru.Services.Loyalty.LoyaltyLedger;

namespace Connect_Guru.Services.Loyalty
{
    public class LoyaltyJobResult
    {
        public int AutoApproved { get; set; }
        public int PointsUnlocked { get; set; }
        public int PointsExpired { get; set; }
        public int RemindersSent { get; set; }
        public int MerchantsChanged { get; set; }
        public int CardsExpired { get; set; }
        public int SettlementsCancelled { get; set; }
        public int CodesExpired { get; set; }
        public bool HasWork => AutoApproved + PointsUnlocked + PointsExpired + RemindersSent + MerchantsChanged + CardsExpired + SettlementsCancelled + CodesExpired > 0;
        public override string ToString() =>
            $"autoApproved={AutoApproved} unlocked={PointsUnlocked} expired={PointsExpired} reminders={RemindersSent} " +
            $"merchants={MerchantsChanged} cards={CardsExpired} settlements={SettlementsCancelled} codes={CodesExpired}";
    }

    /// <summary>
    /// Time-based rules (PDF p.4–6). Every step is idempotent and works in small batches, so running it
    /// again (or on two servers at once) never double-applies anything.
    /// </summary>
    public class LoyaltyJobs
    {
        private const int BatchSize = 500;
        private readonly LoyaltyDb _db;
        private readonly LoyaltySettingsService _settings;
        private readonly NotificationService _notify;
        private readonly ILogger<LoyaltyJobs> _logger;

        public LoyaltyJobs(LoyaltyDb db, LoyaltySettingsService settings, NotificationService notify, ILogger<LoyaltyJobs> logger)
        {
            _db = db; _settings = settings; _notify = notify; _logger = logger;
        }

        public async Task<LoyaltyJobResult> RunAllAsync(CancellationToken ct = default)
        {
            var res = new LoyaltyJobResult();
            async Task Step(string name, Func<Task> f)
            {
                if (ct.IsCancellationRequested) return;
                try { await f(); }
                catch (Exception ex) { _logger.LogError(ex, "Loyalty job step {Step} failed.", name); }
            }
            await Step("auto-approve", async () => res.AutoApproved = await AutoApproveAsync());
            await Step("unlock", async () => res.PointsUnlocked = await UnlockAsync());
            await Step("expire", async () => res.PointsExpired = await ExpireAsync());
            await Step("reminders", async () => res.RemindersSent = await RemindAsync());
            await Step("merchant-limits", async () => res.MerchantsChanged = await MerchantLimitsAsync());
            await Step("housekeeping", async () => (res.CardsExpired, res.SettlementsCancelled, res.CodesExpired) = await HousekeepingAsync());
            return res;
        }

        /// <summary>48 h without merchant action → AutoApproved (PDF p.4).</summary>
        public async Task<int> AutoApproveAsync()
        {
            var total = 0;
            while (true)
            {
                var n = await _db.InTransactionAsync(async (conn, tx) =>
                {
                    var now = await NowAsync(conn, tx);
                    var ids = await ListAsync(conn, tx, $@"SELECT RewardTransactionId FROM RewardTransactions
                        WHERE Status = 'Pending' AND ActionDeadline <= @Now ORDER BY ActionDeadline LIMIT {BatchSize} FOR UPDATE SKIP LOCKED",
                        r => L(r, "RewardTransactionId"), ("@Now", now));
                    foreach (var id in ids)
                    {
                        await ExecAsync(conn, tx, "UPDATE RewardTransactions SET Status = 'AutoApproved', AutoApprovedAt = @Now WHERE RewardTransactionId = @Id",
                            ("@Now", now), ("@Id", id));
                        await AddClaimActionAsync(conn, tx, id, "AutoApproved", null, null, null, null, null, "System", "No merchant action within the review window", now);
                    }
                    return ids.Count;
                });
                total += n;
                if (n < BatchSize) return total;
            }
        }

        /// <summary>Locked batches past UnlockAt become redeemable; one wallet transaction per customer.</summary>
        public async Task<int> UnlockAsync()
        {
            var unlocked = 0;
            await using var conn0 = await _db.OpenAsync();
            var users = await ListAsync(conn0, null, $@"SELECT DISTINCT UserId FROM PointBatches WHERE Status = 'Locked' AND UnlockAt <= NOW() LIMIT {BatchSize}",
                r => I(r, "UserId"));
            foreach (var userId in users)
            {
                var pts = await _db.InTransactionAsync(async (conn, tx) =>
                {
                    var now = await NowAsync(conn, tx);
                    var wallet = await LockWalletAsync(conn, tx, userId);
                    var batches = await ListAsync(conn, tx, @"SELECT * FROM PointBatches WHERE UserId = @U AND Status = 'Locked' AND UnlockAt <= @Now FOR UPDATE",
                        MapBatch, ("@U", userId), ("@Now", now));
                    var sum = 0;
                    foreach (var b in batches)
                    {
                        await ExecAsync(conn, tx, "UPDATE PointBatches SET Status = IF(PointsRemaining > 0, 'Available', 'Consumed') WHERE PointBatchId = @B", ("@B", b.PointBatchId));
                        if (b.PointsRemaining <= 0) continue;
                        await ApplyWalletAsync(conn, tx, wallet, b.PointsRemaining, -b.PointsRemaining, "Unlock", b.PointsRemaining, b.PointBatchId,
                            b.SourceType == "Purchase" ? "RewardTransaction" : b.SourceType, b.SourceId,
                            b.SourceType == "Purchase" ? "Points unlocked — ready to redeem" : $"{b.SourceType} points unlocked");
                        sum += b.PointsRemaining;
                    }
                    return sum;
                });
                if (pts > 0)
                    await _notify.NotifyAsync(userId, $"{pts:N0} points are ready to use ✅", "Your locked points are now available to redeem in the rewards marketplace.",
                        "PointsAvailable", "Wallet", null);
                unlocked += pts;
            }
            return unlocked;
        }

        /// <summary>Each batch expires 3 months after credit (PDF p.6). Unspent points are removed from the wallet.</summary>
        public async Task<int> ExpireAsync()
        {
            var expired = 0;
            await using var conn0 = await _db.OpenAsync();
            var users = await ListAsync(conn0, null, $@"SELECT DISTINCT UserId FROM PointBatches
                WHERE Status IN ('Available','Locked') AND ExpiresAt <= NOW() LIMIT {BatchSize}", r => I(r, "UserId"));
            foreach (var userId in users)
            {
                var pts = await _db.InTransactionAsync(async (conn, tx) =>
                {
                    var now = await NowAsync(conn, tx);
                    var wallet = await LockWalletAsync(conn, tx, userId);
                    var batches = await ListAsync(conn, tx, @"SELECT * FROM PointBatches WHERE UserId = @U AND Status IN ('Available','Locked') AND ExpiresAt <= @Now FOR UPDATE",
                        MapBatch, ("@U", userId), ("@Now", now));
                    var sum = 0;
                    foreach (var b in batches)
                    {
                        await ExecAsync(conn, tx, "UPDATE PointBatches SET Status = 'Expired', PointsRemaining = 0 WHERE PointBatchId = @B", ("@B", b.PointBatchId));
                        if (b.PointsRemaining <= 0) continue;
                        var fromLocked = b.Status == BatchStatus.Locked;
                        await ApplyWalletAsync(conn, tx, wallet, fromLocked ? 0 : -b.PointsRemaining, fromLocked ? -b.PointsRemaining : 0, "Expiry",
                            -b.PointsRemaining, b.PointBatchId, null, null, $"{b.PointsRemaining:N0} points expired (credited {b.CreditedAt:d MMM yyyy})",
                            expired: b.PointsRemaining);
                        sum += b.PointsRemaining;
                    }
                    return sum;
                });
                if (pts > 0)
                    await _notify.NotifyAsync(userId, $"{pts:N0} points expired", "Some of your points reached their 3-month expiry. Redeem earlier next time!",
                        "PointsExpired", "Wallet", null);
                expired += pts;
            }
            return expired;
        }

        /// <summary>"Expiring soon" reminder, once per batch (PDF p.6: notifications remind users before expiry).</summary>
        public async Task<int> RemindAsync()
        {
            var cfg = await _settings.GetAsync();
            if (cfg.ExpiryReminderDays <= 0) return 0;
            var sent = 0;
            await using var conn0 = await _db.OpenAsync();
            var rows = await ListAsync(conn0, null, $@"SELECT UserId, SUM(PointsRemaining) AS Pts, MIN(ExpiresAt) AS FirstExp FROM PointBatches
                WHERE Status = 'Available' AND PointsRemaining > 0 AND ExpiryRemindedAt IS NULL
                  AND ExpiresAt > NOW() AND ExpiresAt <= NOW() + INTERVAL @D DAY
                GROUP BY UserId LIMIT {BatchSize}", r => (User: I(r, "UserId"), Pts: I(r, "Pts"), First: T(r, "FirstExp")), ("@D", cfg.ExpiryReminderDays));
            foreach (var (user, pts, first) in rows)
            {
                var marked = await ExecAsync(conn0, null, @"UPDATE PointBatches SET ExpiryRemindedAt = NOW()
                    WHERE UserId = @U AND Status = 'Available' AND PointsRemaining > 0 AND ExpiryRemindedAt IS NULL
                      AND ExpiresAt > NOW() AND ExpiresAt <= NOW() + INTERVAL @D DAY", ("@U", user), ("@D", cfg.ExpiryReminderDays));
                if (marked == 0) continue;   // another run got there first
                await _notify.NotifyAsync(user, $"{pts:N0} points expire soon ⏳",
                    $"Use them before {first:d MMM yyyy} — browse rewards in the marketplace.", "PointsExpiring", "Wallet", null);
                sent++;
            }
            return sent;
        }

        /// <summary>Date limit / amount limit re-check for every enrolled merchant that would change state (PDF p.5).</summary>
        public async Task<int> MerchantLimitsAsync()
        {
            await using var conn0 = await _db.OpenAsync();
            var ids = await ListAsync(conn0, null, @"SELECT BusinessId FROM MerchantLoyaltyAccounts
                WHERE IsEnrolled = 1 AND LoyaltyStatus <> 'Suspended' AND (
                    (LoyaltyStatus = 'Active' AND OutstandingAmount > 0 AND (OutstandingAmount >= AmountLimit
                        OR (OutstandingSince IS NOT NULL AND OutstandingSince + INTERVAL SettlementCycleDays DAY <= NOW())))
                 OR (LoyaltyStatus = 'Inactive' AND (OutstandingAmount <= 0 OR (OutstandingAmount < AmountLimit
                        AND (OutstandingSince IS NULL OR OutstandingSince + INTERVAL SettlementCycleDays DAY > NOW())))))",
                r => I(r, "BusinessId"));
            var changed = 0;
            foreach (var id in ids)
            {
                var (status, owner, outstanding, reason) = await _db.InTransactionAsync(async (conn, tx) =>
                {
                    var a = await LockMerchantAsync(conn, tx, id);
                    if (a == null) return ((string?)null, 0, 0m, (string?)null);
                    var now = await NowAsync(conn, tx);
                    var s = await EvaluateMerchantStatusAsync(conn, tx, a, now, null, "LimitsOk");
                    return (s, a.OwnerUserId, a.OutstandingAmount, a.InactiveReason);
                });
                if (status == null) continue;
                changed++;
                if (status == MerchantStatus.Inactive)
                    await _notify.NotifyAsync(owner, "Rewards paused — settlement due",
                        reason == "DateLimit"
                            ? $"Your dues of ₹{outstanding:N2} passed the settlement cycle. Settle in the app to resume rewards."
                            : $"Your dues reached ₹{outstanding:N2}. Settle in the app to resume rewards.",
                        "MerchantInactive", "Business", id);
                else
                    await _notify.NotifyAsync(owner, "Rewards resumed", "Customers can earn rewards at your business again.", "MerchantReactivated", "Business", id);
            }
            return changed;
        }

        public async Task<(int Cards, int Settlements, int Codes)> HousekeepingAsync()
        {
            await using var conn = await _db.OpenAsync();
            var cards = await ExecAsync(conn, null, "UPDATE ScratchCards SET Status = 'Expired' WHERE Status = 'Unscratched' AND ExpiresAt IS NOT NULL AND ExpiresAt <= NOW()");
            var settlements = await ExecAsync(conn, null, "UPDATE MerchantSettlements SET Status = 'Cancelled' WHERE Status = 'Created' AND CreatedAt <= NOW() - INTERVAL 1 DAY");
            var codes = await ExecAsync(conn, null, "UPDATE RewardVoucherCodes SET Status = 'Expired' WHERE Status = 'Available' AND ExpiresAt IS NOT NULL AND ExpiresAt <= NOW()");
            return (cards, settlements, codes);
        }
    }

    /// <summary>Runs <see cref="LoyaltyJobs"/> every Loyalty:JobIntervalSeconds (default 60). Disable with Loyalty:JobsEnabled=false.</summary>
    public class LoyaltyBackgroundService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IConfiguration _config;
        private readonly ILogger<LoyaltyBackgroundService> _logger;

        public LoyaltyBackgroundService(IServiceScopeFactory scopes, IConfiguration config, ILogger<LoyaltyBackgroundService> logger)
        {
            _scopes = scopes; _config = config; _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_config.GetValue("Loyalty:JobsEnabled", true)) { _logger.LogInformation("Loyalty jobs disabled."); return; }
            var interval = TimeSpan.FromSeconds(Math.Clamp(_config.GetValue("Loyalty:JobIntervalSeconds", 60), 5, 3600));
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);   // let the app finish starting
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var res = await scope.ServiceProvider.GetRequiredService<LoyaltyJobs>().RunAllAsync(stoppingToken);
                    if (res.HasWork) _logger.LogInformation("Loyalty jobs: {Result}", res.ToString());
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { _logger.LogError(ex, "Loyalty jobs run failed."); }
                try { await Task.Delay(interval, stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }
    }
}

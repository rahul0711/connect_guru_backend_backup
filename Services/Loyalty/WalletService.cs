using Connect_Guru.DTOs.Loyalty;
using Connect_Guru.Models.Loyalty;
using MySql.Data.MySqlClient;
using static Connect_Guru.Services.Loyalty.LoyaltyDb;
using static Connect_Guru.Services.Loyalty.LoyaltyLedger;

namespace Connect_Guru.Services.Loyalty
{
    /// <summary>Customer wallet (PDF p.6): available / locked / expiring soon, history, scratch cards.</summary>
    public class WalletService
    {
        private readonly LoyaltyDb _db;
        private readonly LoyaltySettingsService _settings;
        private readonly NotificationService _notify;

        public WalletService(LoyaltyDb db, LoyaltySettingsService settings, NotificationService notify)
        {
            _db = db; _settings = settings; _notify = notify;
        }

        public async Task<WalletDto> GetWalletAsync(int userId)
        {
            var cfg = await _settings.GetAsync();
            await using var conn = await _db.OpenAsync();
            var now = await NowAsync(conn, null);
            var w = await FirstAsync(conn, null, "SELECT * FROM Wallets WHERE UserId = @U", MapWallet, ("@U", userId)) ?? new Wallet { UserId = userId };

            int expiring = 0; DateTime? nextExpiry = null, nextUnlock = null;
            await ListAsync(conn, null, @"SELECT
                    (SELECT COALESCE(SUM(PointsRemaining), 0) FROM PointBatches WHERE UserId = @U AND Status = 'Available' AND ExpiresAt <= @Soon) AS Exp,
                    (SELECT MIN(ExpiresAt) FROM PointBatches WHERE UserId = @U AND Status = 'Available' AND PointsRemaining > 0) AS NextExp,
                    (SELECT MIN(UnlockAt) FROM PointBatches WHERE UserId = @U AND Status = 'Locked' AND PointsRemaining > 0) AS NextUnl",
                r => { expiring = I(r, "Exp"); nextExpiry = TN(r, "NextExp"); nextUnlock = TN(r, "NextUnl"); return 0; },
                ("@U", userId), ("@Soon", now.AddDays(Math.Max(1, cfg.ExpiryReminderDays))));
            var cards = Convert.ToInt32(await ScalarAsync(conn, null,
                "SELECT COUNT(*) FROM ScratchCards WHERE UserId = @U AND Status = 'Unscratched' AND (ExpiresAt IS NULL OR ExpiresAt > @Now)",
                ("@U", userId), ("@Now", now)));

            return new WalletDto
            {
                AvailablePoints = w.AvailablePoints, LockedPoints = w.LockedPoints, ExpiringSoonPoints = expiring,
                NextExpiryAt = nextExpiry, NextUnlockAt = nextUnlock, PointValueInRupees = cfg.PointValueInRupees,
                AvailableValueInRupees = Math.Round(w.AvailablePoints * cfg.PointValueInRupees, 2),
                LifetimeEarned = w.LifetimeEarned, LifetimeRedeemed = w.LifetimeRedeemed, LifetimeExpired = w.LifetimeExpired,
                LifetimeReversed = w.LifetimeReversed, UnscratchedCards = cards, LockHours = cfg.EffectiveLockHours,
                ExpiryMonths = cfg.PointExpiryMonths, ExpiryReminderDays = cfg.ExpiryReminderDays,
            };
        }

        public async Task<PagedDto<WalletEntryDto>> GetHistoryAsync(int userId, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*) FROM PointLedger WHERE UserId = @U", ("@U", userId)));
            var items = await ListAsync(conn, null, $@"
                SELECT l.*, t.TxnRef, rd.RedemptionRef
                FROM PointLedger l
                LEFT JOIN RewardTransactions t ON l.ReferenceType = 'RewardTransaction' AND t.RewardTransactionId = l.ReferenceId
                LEFT JOIN Redemptions rd ON l.ReferenceType = 'Redemption' AND rd.RedemptionId = l.ReferenceId
                WHERE l.UserId = @U ORDER BY l.CreatedAt DESC, l.PointLedgerId DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                r => new WalletEntryDto
                {
                    EntryType = S(r, "EntryType"), Title = SN(r, "Note") ?? S(r, "EntryType"), Points = I(r, "Points"),
                    AvailableAfter = I(r, "AvailableAfter"), LockedAfter = I(r, "LockedAfter"), ReferenceType = SN(r, "ReferenceType"),
                    Reference = SN(r, "TxnRef") ?? SN(r, "RedemptionRef"), CreatedAt = T(r, "CreatedAt"),
                }, ("@U", userId));
            return new PagedDto<WalletEntryDto> { Items = items, Page = page, PageSize = pageSize, Total = total };
        }

        // ── scratch cards (PDF p.6 gamification) ────────────────────────────────

        public static ScratchCard MapCard(MySqlDataReader r) => new()
        {
            ScratchCardId = L(r, "ScratchCardId"), UserId = I(r, "UserId"), RewardTransactionId = LN(r, "RewardTransactionId"),
            BusinessName = SN(r, "BusinessName"), BonusPoints = I(r, "BonusPoints"), Status = S(r, "Status"),
            CreatedAt = T(r, "CreatedAt"), ScratchedAt = TN(r, "ScratchedAt"), ExpiresAt = TN(r, "ExpiresAt"),
        };

        public static ScratchCardDto ToCardDto(ScratchCard c) => new()
        {
            ScratchCardId = c.ScratchCardId, Status = c.Status, BonusPoints = c.Status == "Scratched" ? c.BonusPoints : null,
            BusinessName = c.BusinessName, CreatedAt = c.CreatedAt, ExpiresAt = c.ExpiresAt, ScratchedAt = c.ScratchedAt,
        };

        public async Task<List<ScratchCardDto>> GetScratchCardsAsync(int userId)
        {
            await using var conn = await _db.OpenAsync();
            var cards = await ListAsync(conn, null, @"SELECT s.*, b.BusinessName FROM ScratchCards s
                LEFT JOIN RewardTransactions t ON t.RewardTransactionId = s.RewardTransactionId
                LEFT JOIN Businesses b ON b.BusinessId = t.BusinessId
                WHERE s.UserId = @U ORDER BY (s.Status = 'Unscratched') DESC, s.CreatedAt DESC LIMIT 100", MapCard, ("@U", userId));
            return cards.Select(ToCardDto).ToList();
        }

        /// <summary>Reveals the bonus. The bonus batch stays locked until the purchase's points unlock (a rollback takes it back).</summary>
        public async Task<ScratchCardDto> ScratchAsync(int userId, long cardId)
        {
            var cfg = await _settings.GetAsync();
            var card = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var now = await NowAsync(conn, tx);
                var wallet = await LockWalletAsync(conn, tx, userId);
                var c = await FirstAsync(conn, tx, "SELECT s.*, NULL AS BusinessName FROM ScratchCards s WHERE s.ScratchCardId = @S AND s.UserId = @U FOR UPDATE",
                    MapCard, ("@S", cardId), ("@U", userId)) ?? throw LoyaltyException.NotFound("Scratch card not found.");
                if (c.Status == "Scratched") return c;
                if (c.Status != "Unscratched") throw LoyaltyException.Conflict($"This scratch card is {c.Status.ToLowerInvariant()}.");
                if (c.ExpiresAt.HasValue && c.ExpiresAt <= now)
                {
                    await ExecAsync(conn, tx, "UPDATE ScratchCards SET Status = 'Expired' WHERE ScratchCardId = @S", ("@S", cardId));
                    throw LoyaltyException.Conflict("This scratch card has expired.");
                }

                var unlockAt = now;
                if (c.RewardTransactionId.HasValue)
                {
                    var claim = await FirstAsync(conn, tx, "SELECT Status, LockUntil FROM RewardTransactions WHERE RewardTransactionId = @T",
                        r => new { Status = S(r, "Status"), LockUntil = T(r, "LockUntil") }, ("@T", c.RewardTransactionId.Value));
                    if (claim?.Status == ClaimStatus.RolledBack) throw LoyaltyException.Conflict("The purchase for this card was rolled back.");
                    if (claim != null && claim.LockUntil > now) unlockAt = claim.LockUntil;
                }
                var locked = unlockAt > now;
                var batchId = await InsertBatchAsync(conn, tx, userId, "ScratchCard", c.ScratchCardId, c.BonusPoints,
                    locked ? BatchStatus.Locked : BatchStatus.Available, now, unlockAt, now.AddMonths(cfg.PointExpiryMonths));
                await ApplyWalletAsync(conn, tx, wallet, locked ? 0 : c.BonusPoints, locked ? c.BonusPoints : 0, "Bonus", c.BonusPoints, batchId,
                    "ScratchCard", c.ScratchCardId, $"Scratch card bonus{(locked ? " (unlocks with your purchase points)" : "")}", earned: c.BonusPoints);
                await ExecAsync(conn, tx, "UPDATE ScratchCards SET Status = 'Scratched', ScratchedAt = @Now, PointBatchId = @B WHERE ScratchCardId = @S",
                    ("@Now", now), ("@B", batchId), ("@S", cardId));
                c.Status = "Scratched"; c.ScratchedAt = now;
                return c;
            });
            return ToCardDto(card);
        }

        // ── admin: goodwill credit ──────────────────────────────────────────────

        public async Task CreditAsync(int userId, int points, string reason, int adminUserId, string? ip)
        {
            if (points is <= 0 or > 1_000_000) throw LoyaltyException.BadRequest("Points must be between 1 and 10,00,000.");
            if (string.IsNullOrWhiteSpace(reason)) throw LoyaltyException.BadRequest("A reason is required.");
            var cfg = await _settings.GetAsync();
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                if (await ScalarAsync(conn, tx, "SELECT 1 FROM Users WHERE UserId = @U", ("@U", userId)) == null)
                    throw LoyaltyException.NotFound("Customer not found.");
                var now = await NowAsync(conn, tx);
                var wallet = await LockWalletAsync(conn, tx, userId);
                var batchId = await InsertBatchAsync(conn, tx, userId, "Adjustment", null, points, BatchStatus.Available, now, now, now.AddMonths(cfg.PointExpiryMonths));
                await ApplyWalletAsync(conn, tx, wallet, points, 0, "Adjustment", points, batchId, "Admin", adminUserId,
                    "Bonus from Connect Guru: " + reason.Trim(), earned: points);
                await AuditAsync(conn, tx, adminUserId, "Admin", "Wallet.Credit", "User", userId.ToString(), null,
                    new { points, reason = reason.Trim(), batchId }, ip);
            });
            await _notify.NotifyAsync(userId, $"{points:N0} bonus points added 🎁", "Connect Guru added bonus points to your wallet: " + reason.Trim(),
                "PointsBonus", "Wallet", null);
        }
    }
}

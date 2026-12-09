using Connect_Guru.DTOs.Loyalty;
using Connect_Guru.Models.Loyalty;
using MySql.Data.MySqlClient;
using static Connect_Guru.Services.Loyalty.LoyaltyDb;
using static Connect_Guru.Services.Loyalty.LoyaltyLedger;

namespace Connect_Guru.Services.Loyalty
{
    /// <summary>Redemption marketplace (PDF p.7): closed-loop — points are spent only on listed rewards.</summary>
    public class MarketplaceService
    {
        private const int RefundBatchValidDays = 30;
        private readonly LoyaltyDb _db;
        private readonly LoyaltySettingsService _settings;
        private readonly NotificationService _notify;

        public MarketplaceService(LoyaltyDb db, LoyaltySettingsService settings, NotificationService notify)
        {
            _db = db; _settings = settings; _notify = notify;
        }

        // ═══════════════════════ catalogue ═══════════════════════

        private const string ItemSelect = @"
            SELECT i.*, c.CategoryName_ AS CategoryName, b.BusinessName AS PartnerName,
                   (SELECT COUNT(*) FROM RewardVoucherCodes v WHERE v.RewardItemId = i.RewardItemId AND v.Status = 'Available'
                       AND (v.ExpiresAt IS NULL OR v.ExpiresAt > NOW())) AS CodesAvailable,
                   (SELECT COALESCE(SUM(r.Quantity), 0) FROM Redemptions r WHERE r.RewardItemId = i.RewardItemId
                       AND r.Status NOT IN ('Cancelled','Refunded')) AS RedeemedCount
            FROM RewardItems i
            INNER JOIN (SELECT RewardCategoryId, Name AS CategoryName_, IsActive AS CategoryActive FROM RewardCategories) c ON c.RewardCategoryId = i.RewardCategoryId
            LEFT JOIN Businesses b ON b.BusinessId = i.PartnerBusinessId";

        public static RewardItem MapItem(MySqlDataReader r) => new()
        {
            RewardItemId = I(r, "RewardItemId"), RewardCategoryId = I(r, "RewardCategoryId"), CategoryName = SN(r, "CategoryName"),
            PartnerBusinessId = IN(r, "PartnerBusinessId"), PartnerName = SN(r, "PartnerName"), Title = S(r, "Title"),
            Description = SN(r, "Description"), ImageUrl = SN(r, "ImageUrl"), PointsCost = I(r, "PointsCost"), MrpAmount = DN(r, "MrpAmount"),
            FulfilmentType = S(r, "FulfilmentType"), StockQuantity = IN(r, "StockQuantity"), PerUserLimit = IN(r, "PerUserLimit"),
            ValidFrom = TN(r, "ValidFrom"), ValidTo = TN(r, "ValidTo"), Terms = SN(r, "Terms"), DisplayOrder = I(r, "DisplayOrder"),
            IsActive = B(r, "IsActive"), CodesAvailable = I(r, "CodesAvailable"), RedeemedCount = I(r, "RedeemedCount"),
        };

        public static RewardItemDto ToDto(RewardItem i) => new()
        {
            RewardItemId = i.RewardItemId, RewardCategoryId = i.RewardCategoryId, CategoryName = i.CategoryName, Title = i.Title,
            Description = i.Description, ImageUrl = i.ImageUrl, PointsCost = i.PointsCost, MrpAmount = i.MrpAmount,
            FulfilmentType = i.FulfilmentType, NeedsDeliveryAddress = i.FulfilmentType == FulfilmentType.Physical,
            Remaining = i.Remaining, InStock = i.Remaining is null or > 0, PerUserLimit = i.PerUserLimit, ValidTo = i.ValidTo,
            Terms = i.Terms, PartnerName = i.PartnerName,
        };

        private const string LiveFilter = @" i.IsActive = 1 AND c.CategoryActive = 1
            AND (i.ValidFrom IS NULL OR i.ValidFrom <= NOW()) AND (i.ValidTo IS NULL OR i.ValidTo >= NOW())";

        public async Task<List<RewardCategoryDto>> GetCategoriesAsync()
        {
            await using var conn = await _db.OpenAsync();
            return await ListAsync(conn, null, @"SELECT c.*, (SELECT COUNT(*) FROM RewardItems i WHERE i.RewardCategoryId = c.RewardCategoryId AND i.IsActive = 1
                    AND (i.ValidFrom IS NULL OR i.ValidFrom <= NOW()) AND (i.ValidTo IS NULL OR i.ValidTo >= NOW())) AS ItemCount
                FROM RewardCategories c WHERE c.IsActive = 1 ORDER BY c.DisplayOrder, c.Name",
                r => new RewardCategoryDto { RewardCategoryId = I(r, "RewardCategoryId"), Name = S(r, "Name"), IconUrl = SN(r, "IconUrl"), ItemCount = I(r, "ItemCount") });
        }

        public async Task<List<RewardItemDto>> GetLiveItemsAsync(int? categoryId, int? maxPoints, string? q)
        {
            await using var conn = await _db.OpenAsync();
            var sql = ItemSelect + " WHERE" + LiveFilter;
            var ps = new List<(string, object?)>();
            if (categoryId.HasValue) { sql += " AND i.RewardCategoryId = @C"; ps.Add(("@C", categoryId.Value)); }
            if (maxPoints.HasValue) { sql += " AND i.PointsCost <= @M"; ps.Add(("@M", maxPoints.Value)); }
            if (!string.IsNullOrWhiteSpace(q)) { sql += " AND (i.Title LIKE @Q OR i.Description LIKE @Q)"; ps.Add(("@Q", Like(q))); }
            sql += " ORDER BY i.DisplayOrder, i.PointsCost, i.RewardItemId LIMIT 200";
            return (await ListAsync(conn, null, sql, MapItem, ps.ToArray())).Select(ToDto).ToList();
        }

        public async Task<RewardItemDto?> GetLiveItemAsync(int id)
        {
            await using var conn = await _db.OpenAsync();
            var i = await FirstAsync(conn, null, ItemSelect + " WHERE i.RewardItemId = @Id AND" + LiveFilter, MapItem, ("@Id", id));
            return i == null ? null : ToDto(i);
        }

        // ═══════════════════════ redeem ═══════════════════════

        public async Task<RedemptionDto> RedeemAsync(int userId, RedeemRequestDto dto)
        {
            var qty = dto.Quantity;
            if (qty is < 1 or > 10) throw LoyaltyException.BadRequest("Quantity must be between 1 and 10.");
            var redemptionId = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var now = await NowAsync(conn, tx);
                var wallet = await LockWalletAsync(conn, tx, userId);                                    // wallet
                var item = await FirstAsync(conn, tx, ItemSelect + " WHERE i.RewardItemId = @Id FOR UPDATE OF i", MapItem, ("@Id", dto.RewardItemId))
                    ?? throw LoyaltyException.NotFound("Reward not found.");                            // item (stock)
                var catActive = Convert.ToBoolean(await ScalarAsync(conn, tx, "SELECT IsActive FROM RewardCategories WHERE RewardCategoryId = @C", ("@C", item.RewardCategoryId)));
                if (!item.IsActive || !catActive || (item.ValidFrom.HasValue && item.ValidFrom > now) || (item.ValidTo.HasValue && item.ValidTo < now))
                    throw LoyaltyException.Conflict("This reward is not available right now.");

                if (item.FulfilmentType == FulfilmentType.Physical &&
                    (string.IsNullOrWhiteSpace(dto.DeliveryName) || string.IsNullOrWhiteSpace(dto.DeliveryPhone) || string.IsNullOrWhiteSpace(dto.DeliveryAddress)))
                    throw LoyaltyException.BadRequest("Please enter the delivery name, phone and address.");

                if (item.StockQuantity.HasValue && item.StockQuantity.Value < qty)
                    throw LoyaltyException.Conflict(item.StockQuantity.Value == 0 ? "This reward is out of stock." : $"Only {item.StockQuantity.Value} left.");
                if (item.PerUserLimit.HasValue)
                {
                    var mine = Convert.ToInt32(await ScalarAsync(conn, tx, @"SELECT COALESCE(SUM(Quantity), 0) FROM Redemptions
                        WHERE UserId = @U AND RewardItemId = @I AND Status NOT IN ('Cancelled','Refunded')", ("@U", userId), ("@I", item.RewardItemId)));
                    if (mine + qty > item.PerUserLimit.Value)
                        throw LoyaltyException.Conflict($"You can redeem this reward at most {item.PerUserLimit.Value} time(s).");
                }

                long totalL = (long)item.PointsCost * qty;
                if (totalL > int.MaxValue) throw LoyaltyException.BadRequest("Quantity too large.");
                var total = (int)totalL;
                if (wallet.AvailablePoints < total)
                    throw LoyaltyException.Conflict($"You need {total:N0} available points — you have {wallet.AvailablePoints:N0}." +
                        (wallet.LockedPoints > 0 ? $" {wallet.LockedPoints:N0} more unlock soon." : ""));

                // voucher codes first (so an empty pool fails before points move)
                List<(long Id, string Code)> codes = new();
                if (item.FulfilmentType == FulfilmentType.VoucherCode)
                {
                    codes = await ListAsync(conn, tx, $@"SELECT VoucherCodeId, Code FROM RewardVoucherCodes
                        WHERE RewardItemId = @I AND Status = 'Available' AND (ExpiresAt IS NULL OR ExpiresAt > @Now)
                        ORDER BY (ExpiresAt IS NULL), ExpiresAt, VoucherCodeId LIMIT {qty} FOR UPDATE",
                        r => (L(r, "VoucherCodeId"), S(r, "Code")), ("@I", item.RewardItemId), ("@Now", now));
                    if (codes.Count < qty) throw LoyaltyException.Conflict(codes.Count == 0 ? "This reward is out of stock." : $"Only {codes.Count} left.");
                }

                var redRef = NewRef("RD", now);
                var status = item.FulfilmentType == FulfilmentType.VoucherCode ? RedemptionStatus.Fulfilled : RedemptionStatus.Confirmed;
                var rid = await InsertAsync(conn, tx, @"INSERT INTO Redemptions (RedemptionRef, UserId, RewardItemId, Quantity, PointsSpent, Status,
                        DeliveryName, DeliveryPhone, DeliveryAddress, FulfilledAt, CreatedAt)
                    VALUES (@Ref, @U, @I, @Q, @P, @S, @DN, @DP, @DA, @F, @Now)",
                    ("@Ref", redRef), ("@U", userId), ("@I", item.RewardItemId), ("@Q", qty), ("@P", total), ("@S", status),
                    ("@DN", dto.DeliveryName?.Trim()), ("@DP", dto.DeliveryPhone?.Trim()), ("@DA", dto.DeliveryAddress?.Trim()),
                    ("@F", status == RedemptionStatus.Fulfilled ? now : null), ("@Now", now));

                // spend the soonest-expiring available points first
                var batches = await ListAsync(conn, tx, @"SELECT * FROM PointBatches
                    WHERE UserId = @U AND Status = 'Available' AND PointsRemaining > 0 AND ExpiresAt > @Now
                    ORDER BY ExpiresAt, PointBatchId FOR UPDATE", MapBatch, ("@U", userId), ("@Now", now));
                var left = total;
                foreach (var b in batches)
                {
                    if (left == 0) break;
                    var take = Math.Min(left, b.PointsRemaining);
                    // MySQL applies SET assignments left to right — decide Status BEFORE PointsRemaining changes
                    await ExecAsync(conn, tx, "UPDATE PointBatches SET Status = IF(PointsRemaining - @T = 0, 'Consumed', Status), PointsRemaining = PointsRemaining - @T WHERE PointBatchId = @B",
                        ("@T", take), ("@B", b.PointBatchId));
                    await ExecAsync(conn, tx, "INSERT INTO RedemptionBatchAllocations (RedemptionId, PointBatchId, Points) VALUES (@R, @B, @P)",
                        ("@R", rid), ("@B", b.PointBatchId), ("@P", take));
                    left -= take;
                }
                if (left > 0)  // wallet total disagrees with batches (e.g. points expiring this second) → refuse, nothing is committed
                    throw LoyaltyException.Conflict("Some of your points have just expired. Please refresh your wallet and try again.");

                await ApplyWalletAsync(conn, tx, wallet, -total, 0, "Redeem", -total, null, "Redemption", rid,
                    $"Redeemed {qty} × {item.Title}", redeemed: total);

                foreach (var (codeId, _) in codes)
                    await ExecAsync(conn, tx, "UPDATE RewardVoucherCodes SET Status = 'Assigned', RedemptionId = @R, AssignedAt = @Now WHERE VoucherCodeId = @C",
                        ("@R", rid), ("@Now", now), ("@C", codeId));
                if (item.StockQuantity.HasValue)
                    await ExecAsync(conn, tx, "UPDATE RewardItems SET StockQuantity = StockQuantity - @Q WHERE RewardItemId = @I", ("@Q", qty), ("@I", item.RewardItemId));
                return rid;
            });

            var red = (await GetRedemptionsAsync(userId, redemptionId)).First();
            await _notify.NotifyAsync(userId, "Reward redeemed 🎉",
                $"{red.Quantity} × {red.RewardTitle} for {red.PointsSpent:N0} points." +
                (red.Status == RedemptionStatus.Fulfilled ? " Your voucher code is in My Rewards." : " We'll let you know when it's on the way."),
                "Redemption", "Redemption", RefId(redemptionId));
            return red;
        }

        private static RedemptionDto ToDto(Redemption r) => new()
        {
            RedemptionRef = r.RedemptionRef, RewardItemId = r.RewardItemId, RewardTitle = r.RewardTitle ?? "", RewardImageUrl = r.RewardImageUrl,
            FulfilmentType = r.FulfilmentType ?? "", Quantity = r.Quantity, PointsSpent = r.PointsSpent, Status = r.Status,
            CanCancel = r.Status == RedemptionStatus.Confirmed, DeliveryName = r.DeliveryName, DeliveryPhone = r.DeliveryPhone,
            DeliveryAddress = r.DeliveryAddress, CreatedAt = r.CreatedAt, FulfilledAt = r.FulfilledAt, CancelledAt = r.CancelledAt,
            CancelReason = r.CancelReason, Vouchers = r.Codes.Select(c => new VoucherDto { Code = c.Code, Pin = c.Pin, ExpiresAt = c.ExpiresAt }).ToList(),
        };

        public const string RedemptionSelect = @"
            SELECT r.*, i.Title AS RewardTitle, i.ImageUrl AS RewardImageUrl, i.FulfilmentType, u.FullName AS CustomerName, u.PhoneNumber AS CustomerPhone
            FROM Redemptions r INNER JOIN RewardItems i ON i.RewardItemId = r.RewardItemId INNER JOIN Users u ON u.UserId = r.UserId";

        public static Redemption MapRedemption(MySqlDataReader r) => new()
        {
            RedemptionId = L(r, "RedemptionId"), RedemptionRef = S(r, "RedemptionRef"), UserId = I(r, "UserId"),
            CustomerName = SN(r, "CustomerName"), CustomerPhone = SN(r, "CustomerPhone"), RewardItemId = I(r, "RewardItemId"),
            RewardTitle = SN(r, "RewardTitle"), RewardImageUrl = SN(r, "RewardImageUrl"), FulfilmentType = SN(r, "FulfilmentType"),
            Quantity = I(r, "Quantity"), PointsSpent = I(r, "PointsSpent"), Status = S(r, "Status"), DeliveryName = SN(r, "DeliveryName"),
            DeliveryPhone = SN(r, "DeliveryPhone"), DeliveryAddress = SN(r, "DeliveryAddress"), FulfilledAt = TN(r, "FulfilledAt"),
            CancelledAt = TN(r, "CancelledAt"), CancelReason = SN(r, "CancelReason"), CreatedAt = T(r, "CreatedAt"),
        };

        public static async Task LoadCodesAsync(MySqlConnection conn, List<Redemption> list)
        {
            foreach (var r in list)
                r.Codes = await ListAsync(conn, null, "SELECT Code, Pin, ExpiresAt FROM RewardVoucherCodes WHERE RedemptionId = @R AND Status IN ('Assigned','Used') ORDER BY VoucherCodeId",
                    x => new VoucherCodeView { Code = S(x, "Code"), Pin = SN(x, "Pin"), ExpiresAt = TN(x, "ExpiresAt") }, ("@R", r.RedemptionId));
        }

        public async Task<List<RedemptionDto>> GetRedemptionsAsync(int userId, long? onlyId = null)
        {
            await using var conn = await _db.OpenAsync();
            var list = await ListAsync(conn, null, RedemptionSelect + " WHERE r.UserId = @U" + (onlyId.HasValue ? " AND r.RedemptionId = @Id" : "") +
                " ORDER BY r.CreatedAt DESC LIMIT 200", MapRedemption, ("@U", userId), ("@Id", onlyId));
            await LoadCodesAsync(conn, list);
            return list.Select(ToDto).ToList();
        }

        // ═══════════════════════ cancel / fulfil ═══════════════════════

        /// <summary>
        /// Cancels a Confirmed redemption and refunds the points into the batches that paid for it.
        /// Points whose batch has expired meanwhile come back in a fresh batch valid for 30 days.
        /// </summary>
        public async Task CancelAsync(string redemptionRef, int? customerUserId, int? adminUserId, string? reason, string? ip)
        {
            var cfg = await _settings.GetAsync();
            var (userId, points, title) = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var peek = await FirstAsync(conn, tx, RedemptionSelect + " WHERE r.RedemptionRef = @R", MapRedemption, ("@R", redemptionRef))
                    ?? throw LoyaltyException.NotFound("Redemption not found.");
                if (customerUserId.HasValue && peek.UserId != customerUserId.Value) throw LoyaltyException.NotFound("Redemption not found.");
                var now = await NowAsync(conn, tx);
                var wallet = await LockWalletAsync(conn, tx, peek.UserId);
                var r = (await FirstAsync(conn, tx, RedemptionSelect + " WHERE r.RedemptionId = @Id FOR UPDATE OF r", MapRedemption, ("@Id", peek.RedemptionId)))!;
                if (r.Status != RedemptionStatus.Confirmed)
                    throw LoyaltyException.Conflict(r.Status == RedemptionStatus.Fulfilled
                        ? "This reward has already been delivered and can't be cancelled."
                        : $"This redemption is already {r.Status.ToLowerInvariant()}.");

                var allocs = await ListAsync(conn, tx, @"SELECT a.PointBatchId, a.Points, b.ExpiresAt FROM RedemptionBatchAllocations a
                    INNER JOIN PointBatches b ON b.PointBatchId = a.PointBatchId WHERE a.RedemptionId = @R FOR UPDATE OF b",
                    x => (Batch: L(x, "PointBatchId"), Points: I(x, "Points"), Expires: T(x, "ExpiresAt")), ("@R", r.RedemptionId));
                var lapsed = 0;
                foreach (var a in allocs)
                {
                    if (a.Expires > now)
                        await ExecAsync(conn, tx, "UPDATE PointBatches SET PointsRemaining = PointsRemaining + @P, Status = 'Available' WHERE PointBatchId = @B",
                            ("@P", a.Points), ("@B", a.Batch));
                    else lapsed += a.Points;
                }
                long? refundBatch = null;
                if (lapsed > 0)
                    refundBatch = await InsertBatchAsync(conn, tx, r.UserId, "Refund", r.RedemptionId, lapsed, BatchStatus.Available, now, now, now.AddDays(RefundBatchValidDays));

                await ApplyWalletAsync(conn, tx, wallet, r.PointsSpent, 0, "Refund", r.PointsSpent, refundBatch, "Redemption", r.RedemptionId,
                    $"Refund for cancelled {r.RewardTitle}", redeemed: -r.PointsSpent);

                await ExecAsync(conn, tx, "UPDATE Redemptions SET Status = 'Cancelled', CancelledAt = @Now, CancelReason = @Re WHERE RedemptionId = @Id",
                    ("@Now", now), ("@Re", string.IsNullOrWhiteSpace(reason) ? (adminUserId.HasValue ? "Cancelled by Connect Guru" : "Cancelled by customer") : reason.Trim()),
                    ("@Id", r.RedemptionId));
                await ExecAsync(conn, tx, "UPDATE RewardVoucherCodes SET Status = 'Void' WHERE RedemptionId = @Id AND Status = 'Assigned'", ("@Id", r.RedemptionId));
                await ExecAsync(conn, tx, "UPDATE RewardItems SET StockQuantity = StockQuantity + @Q WHERE RewardItemId = @I AND StockQuantity IS NOT NULL",
                    ("@Q", r.Quantity), ("@I", r.RewardItemId));
                if (adminUserId.HasValue)
                    await AuditAsync(conn, tx, adminUserId, "Admin", "Redemption.Cancel", "Redemption", r.RedemptionRef, new { r.Status }, new { Status = "Cancelled", reason }, ip);
                return (r.UserId, r.PointsSpent, r.RewardTitle);
            });
            await _notify.NotifyAsync(userId, "Redemption cancelled", $"{title}: {points:N0} points are back in your wallet.", "Redemption", "Redemption", null);
        }

        public async Task FulfilAsync(string redemptionRef, int adminUserId, string? ip)
        {
            var (userId, title) = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var r = await FirstAsync(conn, tx, RedemptionSelect + " WHERE r.RedemptionRef = @R FOR UPDATE OF r", MapRedemption, ("@R", redemptionRef))
                    ?? throw LoyaltyException.NotFound("Redemption not found.");
                if (r.Status != RedemptionStatus.Confirmed) throw LoyaltyException.Conflict($"This redemption is already {r.Status.ToLowerInvariant()}.");
                await ExecAsync(conn, tx, "UPDATE Redemptions SET Status = 'Fulfilled', FulfilledAt = NOW() WHERE RedemptionId = @Id", ("@Id", r.RedemptionId));
                await AuditAsync(conn, tx, adminUserId, "Admin", "Redemption.Fulfil", "Redemption", r.RedemptionRef, null, new { Status = "Fulfilled" }, ip);
                return (r.UserId, r.RewardTitle);
            });
            await _notify.NotifyAsync(userId, "Your reward is on its way 🎁", $"{title} has been fulfilled.", "Redemption", "Redemption", null);
        }

        // ═══════════════════════ admin: catalogue management ═══════════════════════

        public async Task<List<RewardCategory>> AdminCategoriesAsync()
        {
            await using var conn = await _db.OpenAsync();
            return await ListAsync(conn, null, @"SELECT c.*, (SELECT COUNT(*) FROM RewardItems i WHERE i.RewardCategoryId = c.RewardCategoryId) AS ItemCount
                FROM RewardCategories c ORDER BY c.DisplayOrder, c.Name",
                r => new RewardCategory { RewardCategoryId = I(r, "RewardCategoryId"), Name = S(r, "Name"), IconUrl = SN(r, "IconUrl"),
                    DisplayOrder = I(r, "DisplayOrder"), IsActive = B(r, "IsActive"), ItemCount = I(r, "ItemCount") });
        }

        public async Task SaveCategoryAsync(int? id, string name, int displayOrder, bool isActive, string? iconUrl, int adminUserId, string? ip)
        {
            name = (name ?? "").Trim();
            if (name.Length is 0 or > 100) throw LoyaltyException.BadRequest("Category name is required (max 100 characters).");
            try
            {
                await _db.InTransactionAsync(async (conn, tx) =>
                {
                    if (id.HasValue)
                    {
                        var n = await ExecAsync(conn, tx, "UPDATE RewardCategories SET Name = @N, DisplayOrder = @O, IsActive = @A, IconUrl = COALESCE(@I, IconUrl) WHERE RewardCategoryId = @Id",
                            ("@N", name), ("@O", displayOrder), ("@A", isActive), ("@I", iconUrl), ("@Id", id.Value));
                        if (n == 0 && await ScalarAsync(conn, tx, "SELECT 1 FROM RewardCategories WHERE RewardCategoryId = @Id", ("@Id", id.Value)) == null)
                            throw LoyaltyException.NotFound("Category not found.");
                    }
                    else
                        await ExecAsync(conn, tx, "INSERT INTO RewardCategories (Name, DisplayOrder, IsActive, IconUrl) VALUES (@N, @O, @A, @I)",
                            ("@N", name), ("@O", displayOrder), ("@A", isActive), ("@I", iconUrl));
                    await AuditAsync(conn, tx, adminUserId, "Admin", id.HasValue ? "RewardCategory.Update" : "RewardCategory.Create", "RewardCategory",
                        id?.ToString(), null, new { name, displayOrder, isActive }, ip);
                });
            }
            catch (MySqlException ex) when (ex.Number == 1062)
            {
                throw LoyaltyException.Conflict($"A reward category called “{name}” already exists.");
            }
        }

        public async Task DeleteCategoryAsync(int id, int adminUserId, string? ip)
        {
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                if (Convert.ToInt32(await ScalarAsync(conn, tx, "SELECT COUNT(*) FROM RewardItems WHERE RewardCategoryId = @Id", ("@Id", id))) > 0)
                    throw LoyaltyException.Conflict("This category still has rewards. Move or delete them first, or hide the category.");
                if (await ExecAsync(conn, tx, "DELETE FROM RewardCategories WHERE RewardCategoryId = @Id", ("@Id", id)) == 0)
                    throw LoyaltyException.NotFound("Category not found.");
                await AuditAsync(conn, tx, adminUserId, "Admin", "RewardCategory.Delete", "RewardCategory", id.ToString(), null, null, ip);
            });
        }

        public async Task<List<RewardItem>> AdminItemsAsync(int? categoryId, string? q)
        {
            await using var conn = await _db.OpenAsync();
            var sql = ItemSelect + " WHERE 1=1";
            var ps = new List<(string, object?)>();
            if (categoryId.HasValue) { sql += " AND i.RewardCategoryId = @C"; ps.Add(("@C", categoryId.Value)); }
            if (!string.IsNullOrWhiteSpace(q)) { sql += " AND i.Title LIKE @Q"; ps.Add(("@Q", Like(q))); }
            return await ListAsync(conn, null, sql + " ORDER BY i.IsActive DESC, i.RewardCategoryId, i.DisplayOrder, i.RewardItemId", MapItem, ps.ToArray());
        }

        public async Task<RewardItem?> AdminItemAsync(int id)
        {
            await using var conn = await _db.OpenAsync();
            return await FirstAsync(conn, null, ItemSelect + " WHERE i.RewardItemId = @Id", MapItem, ("@Id", id));
        }

        public static string? ValidateItem(RewardItem i)
        {
            if (string.IsNullOrWhiteSpace(i.Title) || i.Title.Trim().Length > 200) return "Title is required (max 200 characters).";
            if (i.PointsCost <= 0) return "Points cost must be at least 1.";
            if (!FulfilmentType.All.Contains(i.FulfilmentType)) return "Choose how the reward is delivered.";
            if (i.StockQuantity is < 0) return "Stock cannot be negative.";
            if (i.PerUserLimit is < 1) return "Per-customer limit must be at least 1 (or empty for no limit).";
            if (i.MrpAmount is < 0) return "Value cannot be negative.";
            if (i.ValidFrom.HasValue && i.ValidTo.HasValue && i.ValidTo < i.ValidFrom) return "End date must be after the start date.";
            return null;
        }

        public async Task<int> SaveItemAsync(RewardItem i, int adminUserId, string? ip)
        {
            if (ValidateItem(i) is string err) throw LoyaltyException.BadRequest(err);
            return await _db.InTransactionAsync(async (conn, tx) =>
            {
                if (await ScalarAsync(conn, tx, "SELECT 1 FROM RewardCategories WHERE RewardCategoryId = @C", ("@C", i.RewardCategoryId)) == null)
                    throw LoyaltyException.BadRequest("Choose a reward category.");
                if (i.PartnerBusinessId.HasValue && await ScalarAsync(conn, tx, "SELECT 1 FROM Businesses WHERE BusinessId = @B", ("@B", i.PartnerBusinessId)) == null)
                    throw LoyaltyException.BadRequest("Partner company not found.");
                var ps = new (string, object?)[]
                {
                    ("@C", i.RewardCategoryId), ("@PB", i.PartnerBusinessId), ("@T", i.Title.Trim()), ("@D", i.Description), ("@Img", i.ImageUrl),
                    ("@P", i.PointsCost), ("@M", i.MrpAmount), ("@F", i.FulfilmentType), ("@S", i.StockQuantity), ("@L", i.PerUserLimit),
                    ("@VF", i.ValidFrom), ("@VT", i.ValidTo), ("@Te", i.Terms), ("@O", i.DisplayOrder), ("@A", i.IsActive), ("@U", adminUserId), ("@Id", i.RewardItemId),
                };
                int id = i.RewardItemId;
                if (id > 0)
                {
                    if (await ExecAsync(conn, tx, @"UPDATE RewardItems SET RewardCategoryId = @C, PartnerBusinessId = @PB, Title = @T, Description = @D,
                            ImageUrl = @Img, PointsCost = @P, MrpAmount = @M, FulfilmentType = @F, StockQuantity = @S, PerUserLimit = @L,
                            ValidFrom = @VF, ValidTo = @VT, Terms = @Te, DisplayOrder = @O, IsActive = @A WHERE RewardItemId = @Id", ps) == 0
                        && await ScalarAsync(conn, tx, "SELECT 1 FROM RewardItems WHERE RewardItemId = @Id", ("@Id", id)) == null)
                        throw LoyaltyException.NotFound("Reward not found.");
                }
                else
                    id = (int)await InsertAsync(conn, tx, @"INSERT INTO RewardItems (RewardCategoryId, PartnerBusinessId, Title, Description, ImageUrl, PointsCost,
                            MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, ValidFrom, ValidTo, Terms, DisplayOrder, IsActive, CreatedBy)
                        VALUES (@C, @PB, @T, @D, @Img, @P, @M, @F, @S, @L, @VF, @VT, @Te, @O, @A, @U)", ps);
                await AuditAsync(conn, tx, adminUserId, "Admin", i.RewardItemId > 0 ? "RewardItem.Update" : "RewardItem.Create", "RewardItem", id.ToString(), null,
                    new { i.Title, i.PointsCost, i.FulfilmentType, i.StockQuantity, i.IsActive }, ip);
                return id;
            });
        }

        public async Task SetItemActiveAsync(int id, bool active, int adminUserId, string? ip)
        {
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                if (await ExecAsync(conn, tx, "UPDATE RewardItems SET IsActive = @A WHERE RewardItemId = @Id", ("@A", active), ("@Id", id)) == 0
                    && await ScalarAsync(conn, tx, "SELECT 1 FROM RewardItems WHERE RewardItemId = @Id", ("@Id", id)) == null)
                    throw LoyaltyException.NotFound("Reward not found.");
                await AuditAsync(conn, tx, adminUserId, "Admin", "RewardItem.SetActive", "RewardItem", id.ToString(), null, new { active }, ip);
            });
        }

        /// <summary>Deletes a reward that was never redeemed; otherwise it must be hidden (redemptions keep their history).</summary>
        public async Task<string?> DeleteItemAsync(int id, int adminUserId, string? ip)
        {
            return await _db.InTransactionAsync(async (conn, tx) =>
            {
                var img = await ScalarAsync(conn, tx, "SELECT ImageUrl FROM RewardItems WHERE RewardItemId = @Id FOR UPDATE", ("@Id", id));
                if (await ScalarAsync(conn, tx, "SELECT 1 FROM RewardItems WHERE RewardItemId = @Id", ("@Id", id)) == null)
                    throw LoyaltyException.NotFound("Reward not found.");
                if (Convert.ToInt32(await ScalarAsync(conn, tx, "SELECT COUNT(*) FROM Redemptions WHERE RewardItemId = @Id", ("@Id", id))) > 0)
                    throw LoyaltyException.Conflict("Customers have redeemed this reward, so it can't be deleted. Hide it instead.");
                await ExecAsync(conn, tx, "DELETE FROM RewardItems WHERE RewardItemId = @Id", ("@Id", id));
                await AuditAsync(conn, tx, adminUserId, "Admin", "RewardItem.Delete", "RewardItem", id.ToString(), null, null, ip);
                return img as string;
            });
        }

        /// <summary>Adds voucher codes (one per line, optional "CODE,PIN"). Returns (added, skippedDuplicates).</summary>
        public async Task<(int Added, int Skipped)> AddCodesAsync(int itemId, string text, DateTime? expiresAt, int adminUserId, string? ip)
        {
            var lines = (text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) throw LoyaltyException.BadRequest("Paste at least one code.");
            if (lines.Count > 5000) throw LoyaltyException.BadRequest("Add at most 5,000 codes at a time.");
            var parsed = new List<(string Code, string? Pin)>();
            foreach (var l in lines)
            {
                var parts = l.Split(',', 2);
                var code = parts[0].Trim();
                var pin = parts.Length > 1 ? parts[1].Trim() : null;
                if (code.Length is 0 or > 120) throw LoyaltyException.BadRequest($"Invalid code: “{(l.Length > 40 ? l[..40] + "…" : l)}”.");
                if (pin is { Length: > 60 }) throw LoyaltyException.BadRequest("PINs can be at most 60 characters.");
                parsed.Add((code, string.IsNullOrEmpty(pin) ? null : pin));
            }
            return await _db.InTransactionAsync(async (conn, tx) =>
            {
                var type = await ScalarAsync(conn, tx, "SELECT FulfilmentType FROM RewardItems WHERE RewardItemId = @Id", ("@Id", itemId)) as string
                    ?? throw LoyaltyException.NotFound("Reward not found.");
                if (type != FulfilmentType.VoucherCode) throw LoyaltyException.BadRequest("Codes can only be added to voucher-code rewards.");
                int added = 0;
                foreach (var (code, pin) in parsed.DistinctBy(p => p.Code))
                    added += await ExecAsync(conn, tx, "INSERT IGNORE INTO RewardVoucherCodes (RewardItemId, Code, Pin, ExpiresAt) VALUES (@I, @C, @P, @E)",
                        ("@I", itemId), ("@C", code), ("@P", pin), ("@E", expiresAt));
                await AuditAsync(conn, tx, adminUserId, "Admin", "RewardItem.AddCodes", "RewardItem", itemId.ToString(), null, new { added }, ip);
                return (added, parsed.Count - added);
            });
        }

        public async Task<(int Available, int Assigned, int Void, int Expired)> CodeStatsAsync(int itemId)
        {
            await using var conn = await _db.OpenAsync();
            var rows = await ListAsync(conn, null, @"SELECT
                    SUM(Status = 'Available' AND (ExpiresAt IS NULL OR ExpiresAt > NOW())) AS A,
                    SUM(Status IN ('Assigned','Used')) AS S, SUM(Status = 'Void') AS V,
                    SUM(Status = 'Expired' OR (Status = 'Available' AND ExpiresAt <= NOW())) AS E
                FROM RewardVoucherCodes WHERE RewardItemId = @I",
                r => (I(r, "A"), I(r, "S"), I(r, "V"), I(r, "E")), ("@I", itemId));
            return rows.FirstOrDefault();
        }
    }
}

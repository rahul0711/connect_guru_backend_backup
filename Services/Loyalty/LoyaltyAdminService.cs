using Connect_Guru.Models.Loyalty;
using MySql.Data.MySqlClient;
using static Connect_Guru.Services.Loyalty.LoyaltyDb;
using static Connect_Guru.Services.Loyalty.LoyaltyLedger;

namespace Connect_Guru.Services.Loyalty
{
    public class LoyaltyOverview
    {
        public int CustomersWithPoints { get; set; }
        public long PointsIssued { get; set; }
        public long PointsLocked { get; set; }
        public long PointsAvailable { get; set; }
        public long PointsRedeemed { get; set; }
        public long PointsExpired { get; set; }
        public long PointsReversed { get; set; }
        public int ClaimsToday { get; set; }
        public int Claims7 { get; set; }
        public int Claims30 { get; set; }
        public decimal BillTotal30 { get; set; }
        public int PendingReview { get; set; }
        public int RolledBack30 { get; set; }
        public int Corrected30 { get; set; }
        public int MerchantsEnrolled { get; set; }
        public int MerchantsActive { get; set; }
        public int MerchantsInactive { get; set; }
        public int MerchantsSuspended { get; set; }
        public decimal TotalOutstanding { get; set; }
        public decimal Settled30 { get; set; }
        public int OpenFraudFlags { get; set; }
        public int RedemptionsToFulfil { get; set; }
        public int OpenTickets { get; set; }
        public int LiveRewards { get; set; }
        public decimal PointValue { get; set; }
        public List<(DateTime Date, int Credited, int Redeemed, int Claims)> Daily { get; set; } = new();
        public List<RewardTransaction> RecentClaims { get; set; } = new();
        public List<MerchantLoyaltyAccount> AtRiskMerchants { get; set; } = new();
    }

    public class ClaimDetail
    {
        public RewardTransaction Txn { get; set; } = new();
        public List<RewardTransactionAction> History { get; set; } = new();
        public PointBatch? Batch { get; set; }
        public ScratchCard? Card { get; set; }
        public List<FraudFlag> Flags { get; set; } = new();
        public string? RuleName { get; set; }
        public string? SettlementRef { get; set; }
    }

    public class MerchantRow
    {
        public MerchantLoyaltyAccount Account { get; set; } = new();
        public int PendingReview { get; set; }
        public int Claims30 { get; set; }
        public DateTime? LastClaimAt { get; set; }
        public string? City { get; set; }
    }

    public class CustomerLoyalty
    {
        public Wallet Wallet { get; set; } = new();
        public List<PointLedgerEntry> Ledger { get; set; } = new();
        public List<RewardTransaction> Claims { get; set; } = new();
        public List<Redemption> Redemptions { get; set; } = new();
        public int OpenFlags { get; set; }
    }

    public class BusinessLoyalty
    {
        public MerchantLoyaltyAccount? Account { get; set; }
        public List<MerchantQrCode> QrCodes { get; set; } = new();
        public List<RewardTransaction> RecentClaims { get; set; } = new();
        public List<MerchantSettlement> Settlements { get; set; } = new();
        public List<MerchantLedgerEntry> Ledger { get; set; } = new();
        public List<MerchantStatusChange> StatusHistory { get; set; } = new();
        public RewardRule? EffectiveRule { get; set; }
        public int PendingReview { get; set; }
    }

    /// <summary>Read models + admin-only writes (reward rules, fraud review) for the web admin dashboard.</summary>
    public class LoyaltyAdminService
    {
        private readonly LoyaltyDb _db;
        private readonly LoyaltySettingsService _settings;

        public LoyaltyAdminService(LoyaltyDb db, LoyaltySettingsService settings)
        {
            _db = db; _settings = settings;
        }

        private const string TxnSelect = @"
            SELECT t.*, b.BusinessName, u.FullName AS CustomerName, u.PhoneNumber AS CustomerPhone
            FROM RewardTransactions t INNER JOIN Businesses b ON b.BusinessId = t.BusinessId INNER JOIN Users u ON u.UserId = t.UserId";

        public record NavCounts(int ToReview, int OpenFraud, int ToFulfil, int OpenTickets);

        /// <summary>Sidebar badges (one cheap round-trip).</summary>
        public async Task<NavCounts> NavCountsAsync()
        {
            await using var conn = await _db.OpenAsync();
            return (await FirstAsync(conn, null, @"SELECT
                (SELECT COUNT(*) FROM RewardTransactions WHERE Status IN ('Pending','Approved','Corrected') AND ActionDeadline > NOW()) AS R,
                (SELECT COUNT(*) FROM FraudFlags WHERE Status = 'Open') AS F,
                (SELECT COUNT(*) FROM Redemptions WHERE Status = 'Confirmed') AS D,
                (SELECT COUNT(*) FROM SupportTickets WHERE Status IN ('Open','InProgress')) AS T",
                r => new NavCounts(I(r, "R"), I(r, "F"), I(r, "D"), I(r, "T"))))!;
        }

        // ── overview ────────────────────────────────────────────────────────────

        public async Task<LoyaltyOverview> OverviewAsync()
        {
            var cfg = await _settings.GetAsync();
            var o = new LoyaltyOverview { PointValue = cfg.PointValueInRupees };
            await using var conn = await _db.OpenAsync();
            var now = await NowAsync(conn, null);
            await ListAsync(conn, null, @"SELECT
                (SELECT COUNT(*) FROM Wallets WHERE AvailablePoints + LockedPoints > 0) AS Cust,
                (SELECT COALESCE(SUM(LifetimeEarned),0) FROM Wallets) AS Issued,
                (SELECT COALESCE(SUM(LockedPoints),0) FROM Wallets) AS Locked,
                (SELECT COALESCE(SUM(AvailablePoints),0) FROM Wallets) AS Avail,
                (SELECT COALESCE(SUM(LifetimeRedeemed),0) FROM Wallets) AS Redeemed,
                (SELECT COALESCE(SUM(LifetimeExpired),0) FROM Wallets) AS Expired,
                (SELECT COALESCE(SUM(LifetimeReversed),0) FROM Wallets) AS Reversed,
                (SELECT COUNT(*) FROM RewardTransactions WHERE ClaimedAt >= @Today) AS CToday,
                (SELECT COUNT(*) FROM RewardTransactions WHERE ClaimedAt >= @D7) AS C7,
                (SELECT COUNT(*) FROM RewardTransactions WHERE ClaimedAt >= @D30) AS C30,
                (SELECT COALESCE(SUM(BillAmount),0) FROM RewardTransactions WHERE ClaimedAt >= @D30 AND Status <> 'RolledBack') AS Bill30,
                (SELECT COUNT(*) FROM RewardTransactions WHERE Status IN ('Pending','Approved','Corrected') AND ActionDeadline > @Now) AS Pend,
                (SELECT COUNT(*) FROM RewardTransactions WHERE ClaimedAt >= @D30 AND Status = 'RolledBack') AS Rb,
                (SELECT COUNT(*) FROM RewardTransactions WHERE ClaimedAt >= @D30 AND Status = 'Corrected') AS Corr,
                (SELECT COUNT(*) FROM MerchantLoyaltyAccounts WHERE IsEnrolled = 1) AS MEn,
                (SELECT COUNT(*) FROM MerchantLoyaltyAccounts WHERE IsEnrolled = 1 AND LoyaltyStatus = 'Active') AS MAct,
                (SELECT COUNT(*) FROM MerchantLoyaltyAccounts WHERE IsEnrolled = 1 AND LoyaltyStatus = 'Inactive') AS MIn,
                (SELECT COUNT(*) FROM MerchantLoyaltyAccounts WHERE IsEnrolled = 1 AND LoyaltyStatus = 'Suspended') AS MSus,
                (SELECT COALESCE(SUM(OutstandingAmount),0) FROM MerchantLoyaltyAccounts WHERE OutstandingAmount > 0) AS Outst,
                (SELECT COALESCE(SUM(Amount),0) FROM MerchantSettlements WHERE Status = 'Paid' AND PaidAt >= @D30) AS Settled,
                (SELECT COUNT(*) FROM FraudFlags WHERE Status = 'Open') AS Fraud,
                (SELECT COUNT(*) FROM Redemptions WHERE Status = 'Confirmed') AS ToFulfil,
                (SELECT COUNT(*) FROM SupportTickets WHERE Status IN ('Open','InProgress')) AS Tickets,
                (SELECT COUNT(*) FROM RewardItems WHERE IsActive = 1) AS Live",
                r =>
                {
                    o.CustomersWithPoints = I(r, "Cust"); o.PointsIssued = L(r, "Issued"); o.PointsLocked = L(r, "Locked");
                    o.PointsAvailable = L(r, "Avail"); o.PointsRedeemed = L(r, "Redeemed"); o.PointsExpired = L(r, "Expired");
                    o.PointsReversed = L(r, "Reversed"); o.ClaimsToday = I(r, "CToday"); o.Claims7 = I(r, "C7"); o.Claims30 = I(r, "C30");
                    o.BillTotal30 = D(r, "Bill30"); o.PendingReview = I(r, "Pend"); o.RolledBack30 = I(r, "Rb"); o.Corrected30 = I(r, "Corr");
                    o.MerchantsEnrolled = I(r, "MEn"); o.MerchantsActive = I(r, "MAct"); o.MerchantsInactive = I(r, "MIn");
                    o.MerchantsSuspended = I(r, "MSus"); o.TotalOutstanding = D(r, "Outst"); o.Settled30 = D(r, "Settled");
                    o.OpenFraudFlags = I(r, "Fraud"); o.RedemptionsToFulfil = I(r, "ToFulfil"); o.OpenTickets = I(r, "Tickets"); o.LiveRewards = I(r, "Live");
                    return 0;
                },
                ("@Today", now.Date), ("@D7", now.AddDays(-7)), ("@D30", now.AddDays(-30)), ("@Now", now));

            var start = now.Date.AddDays(-29);
            var credited = (await ListAsync(conn, null, @"SELECT DATE(CreatedAt) AS D, SUM(Points) AS P FROM PointLedger
                WHERE CreatedAt >= @S AND EntryType IN ('Credit','Bonus','Adjustment','Correction','Reversal') GROUP BY DATE(CreatedAt)",
                r => (T(r, "D").Date, I(r, "P")), ("@S", start))).ToDictionary(x => x.Item1, x => x.Item2);
            var redeemed = (await ListAsync(conn, null, @"SELECT DATE(CreatedAt) AS D, -SUM(Points) AS P FROM PointLedger
                WHERE CreatedAt >= @S AND EntryType = 'Redeem' GROUP BY DATE(CreatedAt)",
                r => (T(r, "D").Date, I(r, "P")), ("@S", start))).ToDictionary(x => x.Item1, x => x.Item2);
            var claims = (await ListAsync(conn, null, "SELECT DATE(ClaimedAt) AS D, COUNT(*) AS C FROM RewardTransactions WHERE ClaimedAt >= @S GROUP BY DATE(ClaimedAt)",
                r => (T(r, "D").Date, I(r, "C")), ("@S", start))).ToDictionary(x => x.Item1, x => x.Item2);
            for (var d = start; d <= now.Date; d = d.AddDays(1))
                o.Daily.Add((d, Math.Max(0, credited.GetValueOrDefault(d)), redeemed.GetValueOrDefault(d), claims.GetValueOrDefault(d)));

            o.RecentClaims = await ListAsync(conn, null, TxnSelect + " ORDER BY t.ClaimedAt DESC LIMIT 8", ClaimService.MapTxn);
            o.AtRiskMerchants = await ListAsync(conn, null, MerchantSelect + @" WHERE a.IsEnrolled = 1 AND
                (a.LoyaltyStatus <> 'Active' OR (a.AmountLimit > 0 AND a.OutstandingAmount >= a.AmountLimit * 0.8))
                ORDER BY (a.LoyaltyStatus = 'Active'), a.OutstandingAmount DESC LIMIT 6", MapMerchant);
            return o;
        }

        // ── claims audit ────────────────────────────────────────────────────────

        public async Task<(List<RewardTransaction> Items, int Total, Dictionary<string, int> Counts)> ClaimsAsync(
            string? status, int? businessId, string? q, bool flaggedOnly, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var now = await NowAsync(conn, null);
            var where = " WHERE 1=1";
            var ps = new List<(string, object?)> { ("@Now", now) };
            if (status == "ToReview") where += " AND t.Status IN ('Pending','Approved','Corrected') AND t.ActionDeadline > @Now";
            else if (!string.IsNullOrEmpty(status)) { where += " AND t.Status = @S"; ps.Add(("@S", status)); }
            if (businessId.HasValue) { where += " AND t.BusinessId = @B"; ps.Add(("@B", businessId)); }
            if (flaggedOnly) where += " AND EXISTS (SELECT 1 FROM FraudFlags f WHERE f.RewardTransactionId = t.RewardTransactionId)";
            if (!string.IsNullOrWhiteSpace(q))
            {
                where += " AND (t.TxnRef LIKE @Q OR u.FullName LIKE @Q OR u.PhoneNumber LIKE @Q OR b.BusinessName LIKE @Q OR t.BillNumber LIKE @Q)";
                ps.Add(("@Q", Like(q)));
            }
            var from = " FROM RewardTransactions t INNER JOIN Businesses b ON b.BusinessId = t.BusinessId INNER JOIN Users u ON u.UserId = t.UserId";
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*)" + from + where, ps.ToArray()));
            var items = await ListAsync(conn, null, TxnSelect + where + $" ORDER BY t.ClaimedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                ClaimService.MapTxn, ps.ToArray());
            var counts = (await ListAsync(conn, null, "SELECT Status, COUNT(*) AS C FROM RewardTransactions GROUP BY Status", r => (S(r, "Status"), I(r, "C"))))
                .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
            counts[""] = counts.Values.Sum();
            counts["ToReview"] = Convert.ToInt32(await ScalarAsync(conn, null,
                "SELECT COUNT(*) FROM RewardTransactions WHERE Status IN ('Pending','Approved','Corrected') AND ActionDeadline > @Now", ("@Now", now)));
            return (items, total, counts);
        }

        public async Task<ClaimDetail?> ClaimDetailAsync(string txnRef)
        {
            await using var conn = await _db.OpenAsync();
            var t = await FirstAsync(conn, null, TxnSelect + " WHERE t.TxnRef = @R", ClaimService.MapTxn, ("@R", txnRef));
            if (t == null) return null;
            var d = new ClaimDetail { Txn = t };
            d.History = await ListAsync(conn, null, @"SELECT a.*, u.FullName AS ActorName FROM RewardTransactionActions a LEFT JOIN Users u ON u.UserId = a.ActorUserId
                WHERE a.RewardTransactionId = @T ORDER BY a.CreatedAt, a.ActionId", r => new RewardTransactionAction
                {
                    ActionId = L(r, "ActionId"), Action = S(r, "Action"), OldBillAmount = DN(r, "OldBillAmount"), NewBillAmount = DN(r, "NewBillAmount"),
                    OldPoints = IN(r, "OldPoints"), NewPoints = IN(r, "NewPoints"), ActorUserId = IN(r, "ActorUserId"), ActorName = SN(r, "ActorName"),
                    ActorType = S(r, "ActorType"), Reason = SN(r, "Reason"), CreatedAt = T(r, "CreatedAt"),
                }, ("@T", t.RewardTransactionId));
            d.Batch = await FirstAsync(conn, null, "SELECT * FROM PointBatches WHERE SourceType = 'Purchase' AND SourceId = @T", MapBatch, ("@T", t.RewardTransactionId));
            d.Card = await FirstAsync(conn, null, "SELECT s.*, NULL AS BusinessName FROM ScratchCards s WHERE s.RewardTransactionId = @T", WalletService.MapCard, ("@T", t.RewardTransactionId));
            d.Flags = await ListAsync(conn, null, FraudSelect + " WHERE f.RewardTransactionId = @T ORDER BY f.CreatedAt DESC", MapFraud, ("@T", t.RewardTransactionId));
            if (t.RewardRuleId.HasValue) d.RuleName = await ScalarAsync(conn, null, "SELECT RuleName FROM RewardRules WHERE RewardRuleId = @R", ("@R", t.RewardRuleId)) as string;
            if (t.MerchantSettlementId.HasValue) d.SettlementRef = await ScalarAsync(conn, null, "SELECT SettlementRef FROM MerchantSettlements WHERE MerchantSettlementId = @S", ("@S", t.MerchantSettlementId)) as string;
            return d;
        }

        // ── merchants ───────────────────────────────────────────────────────────

        public async Task<List<MerchantRow>> MerchantsAsync(string? status, string? q)
        {
            await using var conn = await _db.OpenAsync();
            var now = await NowAsync(conn, null);
            var sql = @"SELECT a.*, b.BusinessName, b.OwnerUserId, b.Status AS BusinessStatus, b.City,
                    (SELECT COUNT(*) FROM RewardTransactions t WHERE t.BusinessId = a.BusinessId AND t.Status IN ('Pending','Approved','Corrected') AND t.ActionDeadline > @Now) AS Pend,
                    (SELECT COUNT(*) FROM RewardTransactions t WHERE t.BusinessId = a.BusinessId AND t.ClaimedAt >= @D30) AS C30,
                    (SELECT MAX(t.ClaimedAt) FROM RewardTransactions t WHERE t.BusinessId = a.BusinessId) AS LastClaim
                FROM MerchantLoyaltyAccounts a INNER JOIN Businesses b ON b.BusinessId = a.BusinessId WHERE a.IsEnrolled = 1";
            var ps = new List<(string, object?)> { ("@Now", now), ("@D30", now.AddDays(-30)) };
            if (!string.IsNullOrEmpty(status)) { sql += " AND a.LoyaltyStatus = @S"; ps.Add(("@S", status)); }
            if (!string.IsNullOrWhiteSpace(q)) { sql += " AND (b.BusinessName LIKE @Q OR b.City LIKE @Q)"; ps.Add(("@Q", Like(q))); }
            sql += " ORDER BY FIELD(a.LoyaltyStatus,'Inactive','Suspended','Active'), a.OutstandingAmount DESC, b.BusinessName";
            return await ListAsync(conn, null, sql, r => new MerchantRow
            {
                Account = MapMerchant(r), PendingReview = I(r, "Pend"), Claims30 = I(r, "C30"), LastClaimAt = TN(r, "LastClaim"), City = SN(r, "City"),
            }, ps.ToArray());
        }

        public async Task<List<(int Id, string Name, string City)>> EnrollableBusinessesAsync()
        {
            await using var conn = await _db.OpenAsync();
            return await ListAsync(conn, null, @"SELECT b.BusinessId, b.BusinessName, b.City FROM Businesses b
                LEFT JOIN MerchantLoyaltyAccounts a ON a.BusinessId = b.BusinessId
                WHERE b.Status = 'Approved' AND (a.BusinessId IS NULL OR a.IsEnrolled = 0) ORDER BY b.BusinessName",
                r => (I(r, "BusinessId"), S(r, "BusinessName"), S(r, "City")));
        }

        public async Task<BusinessLoyalty> BusinessLoyaltyAsync(int businessId)
        {
            var bl = new BusinessLoyalty();
            await using var conn = await _db.OpenAsync();
            var now = await NowAsync(conn, null);
            bl.Account = await FirstAsync(conn, null, MerchantSelect + " WHERE a.BusinessId = @B", MapMerchant, ("@B", businessId));
            bl.EffectiveRule = await ClaimService.ResolveRuleAsync(conn, null, businessId, now);
            if (bl.Account == null) return bl;
            bl.QrCodes = await ListAsync(conn, null, "SELECT * FROM MerchantQrCodes WHERE BusinessId = @B ORDER BY IsActive DESC, QrCodeId DESC LIMIT 30",
                MerchantService.MapQr, ("@B", businessId));
            bl.RecentClaims = await ListAsync(conn, null, TxnSelect + " WHERE t.BusinessId = @B ORDER BY t.ClaimedAt DESC LIMIT 25", ClaimService.MapTxn, ("@B", businessId));
            bl.Settlements = await ListAsync(conn, null, "SELECT * FROM MerchantSettlements WHERE BusinessId = @B ORDER BY CreatedAt DESC LIMIT 25",
                MerchantService.MapSettlement, ("@B", businessId));
            bl.Ledger = await ListAsync(conn, null, "SELECT * FROM MerchantLedger WHERE BusinessId = @B ORDER BY CreatedAt DESC, MerchantLedgerId DESC LIMIT 40",
                r => new MerchantLedgerEntry
                {
                    MerchantLedgerId = L(r, "MerchantLedgerId"), BusinessId = I(r, "BusinessId"), EntryType = S(r, "EntryType"), Amount = D(r, "Amount"),
                    BalanceAfter = D(r, "BalanceAfter"), ReferenceType = SN(r, "ReferenceType"), ReferenceId = LN(r, "ReferenceId"), Note = SN(r, "Note"), CreatedAt = T(r, "CreatedAt"),
                }, ("@B", businessId));
            bl.StatusHistory = await ListAsync(conn, null, "SELECT * FROM MerchantStatusHistory WHERE BusinessId = @B ORDER BY CreatedAt DESC LIMIT 20",
                r => new MerchantStatusChange
                {
                    MerchantStatusHistoryId = L(r, "MerchantStatusHistoryId"), BusinessId = I(r, "BusinessId"), OldStatus = SN(r, "OldStatus"),
                    NewStatus = S(r, "NewStatus"), Reason = S(r, "Reason"), OutstandingAtChange = DN(r, "OutstandingAtChange"),
                    ActorUserId = IN(r, "ActorUserId"), CreatedAt = T(r, "CreatedAt"),
                }, ("@B", businessId));
            bl.PendingReview = Convert.ToInt32(await ScalarAsync(conn, null, @"SELECT COUNT(*) FROM RewardTransactions WHERE BusinessId = @B
                AND Status IN ('Pending','Approved','Corrected') AND ActionDeadline > @Now", ("@B", businessId), ("@Now", now)));
            return bl;
        }

        public async Task<(List<MerchantSettlement> Items, int Total)> SettlementsAsync(string? status, string? q, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var where = " WHERE 1=1";
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrEmpty(status)) { where += " AND s.Status = @S"; ps.Add(("@S", status)); }
            if (!string.IsNullOrWhiteSpace(q)) { where += " AND (b.BusinessName LIKE @Q OR s.SettlementRef LIKE @Q OR s.GatewayOrderId LIKE @Q OR s.GatewayPaymentId LIKE @Q)"; ps.Add(("@Q", Like(q))); }
            var from = " FROM MerchantSettlements s INNER JOIN Businesses b ON b.BusinessId = s.BusinessId";
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*)" + from + where, ps.ToArray()));
            var items = await ListAsync(conn, null, "SELECT s.*, b.BusinessName" + from + where + $" ORDER BY s.CreatedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                MerchantService.MapSettlement, ps.ToArray());
            return (items, total);
        }

        // ── reward rules (PDF p.9 "reward formula management") ──────────────────

        public async Task<List<RewardRule>> RulesAsync()
        {
            await using var conn = await _db.OpenAsync();
            return await ListAsync(conn, null, @"SELECT r.*, c.CategoryName, b.BusinessName,
                    (SELECT COUNT(*) FROM RewardTransactions t WHERE t.RewardRuleId = r.RewardRuleId) AS UsedCount
                FROM RewardRules r LEFT JOIN Categories c ON c.CategoryId = r.CategoryId LEFT JOIN Businesses b ON b.BusinessId = r.BusinessId
                ORDER BY r.IsActive DESC, FIELD(r.Scope,'Global','Category','Business'), r.RewardRuleId DESC", ClaimService.MapRule);
        }

        public async Task<RewardRule?> RuleAsync(int id)
        {
            await using var conn = await _db.OpenAsync();
            return await FirstAsync(conn, null, @"SELECT r.*, c.CategoryName, b.BusinessName FROM RewardRules r
                LEFT JOIN Categories c ON c.CategoryId = r.CategoryId LEFT JOIN Businesses b ON b.BusinessId = r.BusinessId WHERE r.RewardRuleId = @Id",
                ClaimService.MapRule, ("@Id", id));
        }

        public static string? ValidateRule(RewardRule r)
        {
            if (string.IsNullOrWhiteSpace(r.RuleName) || r.RuleName.Trim().Length > 150) return "Rule name is required (max 150 characters).";
            if (r.Scope is not ("Global" or "Category" or "Business")) return "Choose who the rule applies to.";
            if (r.Scope == "Category" && !r.CategoryId.HasValue) return "Choose a category.";
            if (r.Scope == "Business" && !r.BusinessId.HasValue) return "Choose a company.";
            if (r.PointsPerRupee < 0 || r.PointsPerRupee > 100) return "Points per ₹100 must be between 0 and 10,000.";
            if (r.CommissionPercent is < 0 or > 100) return "Commission must be between 0 and 100 %.";
            if (r.MaxPointsPerClaim is < 1) return "Max points per claim must be at least 1 (or empty).";
            if (r.MinBillAmount is < 0) return "Minimum bill cannot be negative.";
            if (r.ValidFrom.HasValue && r.ValidTo.HasValue && r.ValidTo < r.ValidFrom) return "End date must be after the start date.";
            return null;
        }

        public async Task SaveRuleAsync(RewardRule r, int adminUserId, string? ip)
        {
            if (ValidateRule(r) is string err) throw LoyaltyException.BadRequest(err);
            if (r.Scope != "Category") r.CategoryId = null;
            if (r.Scope != "Business") r.BusinessId = null;
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                if (r.CategoryId.HasValue && await ScalarAsync(conn, tx, "SELECT 1 FROM Categories WHERE CategoryId = @C", ("@C", r.CategoryId)) == null)
                    throw LoyaltyException.BadRequest("Category not found.");
                if (r.BusinessId.HasValue && await ScalarAsync(conn, tx, "SELECT 1 FROM Businesses WHERE BusinessId = @B", ("@B", r.BusinessId)) == null)
                    throw LoyaltyException.BadRequest("Company not found.");
                var ps = new (string, object?)[]
                {
                    ("@N", r.RuleName.Trim()), ("@S", r.Scope), ("@C", r.CategoryId), ("@B", r.BusinessId), ("@P", r.PointsPerRupee),
                    ("@Max", r.MaxPointsPerClaim), ("@Min", r.MinBillAmount), ("@Com", r.CommissionPercent), ("@VF", r.ValidFrom),
                    ("@VT", r.ValidTo), ("@A", r.IsActive), ("@U", adminUserId), ("@Id", r.RewardRuleId),
                };
                RewardRule? old = null;
                if (r.RewardRuleId > 0)
                {
                    old = await FirstAsync(conn, tx, "SELECT * FROM RewardRules WHERE RewardRuleId = @Id FOR UPDATE", ClaimService.MapRule, ("@Id", r.RewardRuleId))
                        ?? throw LoyaltyException.NotFound("Rule not found.");
                    await ExecAsync(conn, tx, @"UPDATE RewardRules SET RuleName = @N, Scope = @S, CategoryId = @C, BusinessId = @B, PointsPerRupee = @P,
                        MaxPointsPerClaim = @Max, MinBillAmount = @Min, CommissionPercent = @Com, ValidFrom = @VF, ValidTo = @VT, IsActive = @A
                        WHERE RewardRuleId = @Id", ps);
                }
                else
                    await ExecAsync(conn, tx, @"INSERT INTO RewardRules (RuleName, Scope, CategoryId, BusinessId, PointsPerRupee, MaxPointsPerClaim, MinBillAmount,
                        CommissionPercent, ValidFrom, ValidTo, IsActive, CreatedBy) VALUES (@N, @S, @C, @B, @P, @Max, @Min, @Com, @VF, @VT, @A, @U)", ps);
                await AuditAsync(conn, tx, adminUserId, "Admin", r.RewardRuleId > 0 ? "RewardRule.Update" : "RewardRule.Create", "RewardRule",
                    r.RewardRuleId > 0 ? r.RewardRuleId.ToString() : null,
                    old == null ? null : new { old.RuleName, old.Scope, old.PointsPerRupee, old.CommissionPercent, old.MaxPointsPerClaim, old.IsActive },
                    new { r.RuleName, r.Scope, r.CategoryId, r.BusinessId, r.PointsPerRupee, r.CommissionPercent, r.MaxPointsPerClaim, r.MinBillAmount, r.IsActive }, ip);
            });
        }

        public async Task SetRuleActiveAsync(int id, bool active, int adminUserId, string? ip)
        {
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                var rule = await FirstAsync(conn, tx, "SELECT * FROM RewardRules WHERE RewardRuleId = @Id FOR UPDATE", ClaimService.MapRule, ("@Id", id))
                    ?? throw LoyaltyException.NotFound("Rule not found.");
                if (!active && rule.Scope == "Global")
                {
                    var others = Convert.ToInt32(await ScalarAsync(conn, tx, "SELECT COUNT(*) FROM RewardRules WHERE Scope = 'Global' AND IsActive = 1 AND RewardRuleId <> @Id", ("@Id", id)));
                    if (others == 0) throw LoyaltyException.Conflict("Keep at least one active Global rule — without it no merchant can give points.");
                }
                await ExecAsync(conn, tx, "UPDATE RewardRules SET IsActive = @A WHERE RewardRuleId = @Id", ("@A", active), ("@Id", id));
                await AuditAsync(conn, tx, adminUserId, "Admin", "RewardRule.SetActive", "RewardRule", id.ToString(), new { rule.IsActive }, new { IsActive = active }, ip);
            });
        }

        public async Task DeleteRuleAsync(int id, int adminUserId, string? ip)
        {
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                var rule = await FirstAsync(conn, tx, "SELECT * FROM RewardRules WHERE RewardRuleId = @Id FOR UPDATE", ClaimService.MapRule, ("@Id", id))
                    ?? throw LoyaltyException.NotFound("Rule not found.");
                if (Convert.ToInt32(await ScalarAsync(conn, tx, "SELECT COUNT(*) FROM RewardTransactions WHERE RewardRuleId = @Id", ("@Id", id))) > 0)
                    throw LoyaltyException.Conflict("Claims were calculated with this rule, so it is kept for the audit trail. Deactivate it instead.");
                if (rule.Scope == "Global" && rule.IsActive &&
                    Convert.ToInt32(await ScalarAsync(conn, tx, "SELECT COUNT(*) FROM RewardRules WHERE Scope = 'Global' AND IsActive = 1 AND RewardRuleId <> @Id", ("@Id", id))) == 0)
                    throw LoyaltyException.Conflict("Keep at least one active Global rule.");
                await ExecAsync(conn, tx, "DELETE FROM RewardRules WHERE RewardRuleId = @Id", ("@Id", id));
                await AuditAsync(conn, tx, adminUserId, "Admin", "RewardRule.Delete", "RewardRule", id.ToString(), new { rule.RuleName, rule.Scope, rule.PointsPerRupee }, null, ip);
            });
        }

        // ── fraud monitoring ────────────────────────────────────────────────────

        private const string FraudSelect = @"
            SELECT f.*, t.TxnRef, u.FullName AS CustomerName, b.BusinessName FROM FraudFlags f
            LEFT JOIN RewardTransactions t ON t.RewardTransactionId = f.RewardTransactionId
            LEFT JOIN Users u ON u.UserId = f.UserId LEFT JOIN Businesses b ON b.BusinessId = f.BusinessId";

        private static FraudFlag MapFraud(MySqlDataReader r) => new()
        {
            FraudFlagId = L(r, "FraudFlagId"), RewardTransactionId = LN(r, "RewardTransactionId"), TxnRef = SN(r, "TxnRef"), UserId = IN(r, "UserId"),
            CustomerName = SN(r, "CustomerName"), BusinessId = IN(r, "BusinessId"), BusinessName = SN(r, "BusinessName"), RuleCode = S(r, "RuleCode"),
            Severity = S(r, "Severity"), Details = SN(r, "Details"), Status = S(r, "Status"), ReviewedBy = IN(r, "ReviewedBy"),
            ReviewedAt = TN(r, "ReviewedAt"), CreatedAt = T(r, "CreatedAt"),
        };

        public async Task<(List<FraudFlag> Items, int Total, Dictionary<string, int> Counts)> FraudAsync(string? status, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var where = string.IsNullOrEmpty(status) ? "" : " WHERE f.Status = @S";
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*) FROM FraudFlags f" + where, ("@S", status)));
            var items = await ListAsync(conn, null, FraudSelect + where + $" ORDER BY (f.Status = 'Open') DESC, FIELD(f.Severity,'High','Medium','Low'), f.CreatedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                MapFraud, ("@S", status));
            var counts = (await ListAsync(conn, null, "SELECT Status, COUNT(*) AS C FROM FraudFlags GROUP BY Status", r => (S(r, "Status"), I(r, "C"))))
                .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
            counts[""] = counts.Values.Sum();
            return (items, total, counts);
        }

        public async Task ReviewFraudAsync(long id, string status, int adminUserId, string? ip)
        {
            if (status is not ("Dismissed" or "Confirmed" or "Open")) throw LoyaltyException.BadRequest("Unknown status.");
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                if (await ExecAsync(conn, tx, "UPDATE FraudFlags SET Status = @S, ReviewedBy = @U, ReviewedAt = IF(@S = 'Open', NULL, NOW()) WHERE FraudFlagId = @Id",
                        ("@S", status), ("@U", adminUserId), ("@Id", id)) == 0)
                    throw LoyaltyException.NotFound("Flag not found.");
                await AuditAsync(conn, tx, adminUserId, "Admin", "Fraud.Review", "FraudFlag", id.ToString(), null, new { status }, ip);
            });
        }

        // ── audit log ───────────────────────────────────────────────────────────

        public async Task<(List<AuditLog> Items, int Total)> AuditLogAsync(string? entityType, string? q, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var where = " WHERE 1=1";
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrEmpty(entityType)) { where += " AND a.EntityType = @E"; ps.Add(("@E", entityType)); }
            if (!string.IsNullOrWhiteSpace(q)) { where += " AND (a.Action LIKE @Q OR a.EntityId LIKE @Q OR u.FullName LIKE @Q)"; ps.Add(("@Q", Like(q))); }
            var from = " FROM AuditLogs a LEFT JOIN Users u ON u.UserId = a.ActorUserId";
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*)" + from + where, ps.ToArray()));
            var items = await ListAsync(conn, null, "SELECT a.*, u.FullName AS ActorName" + from + where + $" ORDER BY a.CreatedAt DESC, a.AuditLogId DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                r => new AuditLog
                {
                    AuditLogId = L(r, "AuditLogId"), ActorUserId = IN(r, "ActorUserId"), ActorName = SN(r, "ActorName"), ActorRole = SN(r, "ActorRole"),
                    Action = S(r, "Action"), EntityType = S(r, "EntityType"), EntityId = SN(r, "EntityId"), OldValues = SN(r, "OldValues"),
                    NewValues = SN(r, "NewValues"), IpAddress = SN(r, "IpAddress"), CreatedAt = T(r, "CreatedAt"),
                }, ps.ToArray());
            return (items, total);
        }

        // ── redemptions & wallets ───────────────────────────────────────────────

        public async Task<(List<Redemption> Items, int Total, Dictionary<string, int> Counts)> RedemptionsAsync(string? status, string? q, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var where = " WHERE 1=1";
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrEmpty(status)) { where += " AND r.Status = @S"; ps.Add(("@S", status)); }
            if (!string.IsNullOrWhiteSpace(q)) { where += " AND (r.RedemptionRef LIKE @Q OR u.FullName LIKE @Q OR u.PhoneNumber LIKE @Q OR i.Title LIKE @Q)"; ps.Add(("@Q", Like(q))); }
            var from = " FROM Redemptions r INNER JOIN RewardItems i ON i.RewardItemId = r.RewardItemId INNER JOIN Users u ON u.UserId = r.UserId";
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*)" + from + where, ps.ToArray()));
            var items = await ListAsync(conn, null, MarketplaceService.RedemptionSelect + where +
                $" ORDER BY (r.Status = 'Confirmed') DESC, r.CreatedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}", MarketplaceService.MapRedemption, ps.ToArray());
            await MarketplaceService.LoadCodesAsync(conn, items);
            var counts = (await ListAsync(conn, null, "SELECT Status, COUNT(*) AS C FROM Redemptions GROUP BY Status", r => (S(r, "Status"), I(r, "C"))))
                .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
            counts[""] = counts.Values.Sum();
            return (items, total, counts);
        }

        public async Task<(List<(Wallet W, string Name, string Phone, DateTime? Next)> Items, int Total)> WalletsAsync(string? q, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var where = " WHERE (w.AvailablePoints + w.LockedPoints + w.LifetimeEarned) > 0";
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrWhiteSpace(q)) { where += " AND (u.FullName LIKE @Q OR u.PhoneNumber LIKE @Q OR u.Email LIKE @Q)"; ps.Add(("@Q", Like(q))); }
            var from = " FROM Wallets w INNER JOIN Users u ON u.UserId = w.UserId";
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*)" + from + where, ps.ToArray()));
            var items = await ListAsync(conn, null, "SELECT w.*, u.FullName, u.PhoneNumber, " +
                "(SELECT MIN(ExpiresAt) FROM PointBatches p WHERE p.UserId = w.UserId AND p.Status = 'Available' AND p.PointsRemaining > 0) AS NextExp" +
                from + where + $" ORDER BY (w.AvailablePoints + w.LockedPoints) DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                r => (MapWallet(r), S(r, "FullName"), S(r, "PhoneNumber"), TN(r, "NextExp")), ps.ToArray());
            return (items, total);
        }

        public async Task<CustomerLoyalty> CustomerLoyaltyAsync(int userId)
        {
            var c = new CustomerLoyalty();
            await using var conn = await _db.OpenAsync();
            c.Wallet = await FirstAsync(conn, null, "SELECT * FROM Wallets WHERE UserId = @U", MapWallet, ("@U", userId)) ?? new Wallet { UserId = userId };
            c.Ledger = await ListAsync(conn, null, "SELECT * FROM PointLedger WHERE UserId = @U ORDER BY CreatedAt DESC, PointLedgerId DESC LIMIT 40",
                r => new PointLedgerEntry
                {
                    PointLedgerId = L(r, "PointLedgerId"), UserId = I(r, "UserId"), PointBatchId = LN(r, "PointBatchId"), EntryType = S(r, "EntryType"),
                    Points = I(r, "Points"), AvailableAfter = I(r, "AvailableAfter"), LockedAfter = I(r, "LockedAfter"), ReferenceType = SN(r, "ReferenceType"),
                    ReferenceId = LN(r, "ReferenceId"), Note = SN(r, "Note"), CreatedAt = T(r, "CreatedAt"),
                }, ("@U", userId));
            c.Claims = await ListAsync(conn, null, TxnSelect + " WHERE t.UserId = @U ORDER BY t.ClaimedAt DESC LIMIT 25", ClaimService.MapTxn, ("@U", userId));
            c.Redemptions = await ListAsync(conn, null, MarketplaceService.RedemptionSelect + " WHERE r.UserId = @U ORDER BY r.CreatedAt DESC LIMIT 25",
                MarketplaceService.MapRedemption, ("@U", userId));
            c.OpenFlags = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*) FROM FraudFlags WHERE UserId = @U AND Status = 'Open'", ("@U", userId)));
            return c;
        }

        public async Task<List<(int Id, string Name)>> CategoryOptionsAsync()
        {
            await using var conn = await _db.OpenAsync();
            return await ListAsync(conn, null, "SELECT CategoryId, CategoryName FROM Categories ORDER BY CategoryName", r => (I(r, "CategoryId"), S(r, "CategoryName")));
        }

        public async Task<List<(int Id, string Name)>> BusinessOptionsAsync()
        {
            await using var conn = await _db.OpenAsync();
            return await ListAsync(conn, null, "SELECT BusinessId, BusinessName FROM Businesses WHERE Status = 'Approved' ORDER BY BusinessName", r => (I(r, "BusinessId"), S(r, "BusinessName")));
        }
    }
}

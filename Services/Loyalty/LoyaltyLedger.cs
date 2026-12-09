using System.Text.Json;
using Connect_Guru.Models.Loyalty;
using MySql.Data.MySqlClient;
using static Connect_Guru.Services.Loyalty.LoyaltyDb;

namespace Connect_Guru.Services.Loyalty
{
    /// <summary>
    /// Low-level building blocks that MUST run inside an open transaction. They keep the cached totals
    /// (Wallets, MerchantLoyaltyAccounts.OutstandingAmount) and the append-only ledgers in step.
    /// </summary>
    public static class LoyaltyLedger
    {
        // ── wallet ───────────────────────────────────────────────────────────────

        /// <summary>Creates the wallet if missing and locks it (SELECT … FOR UPDATE).</summary>
        public static async Task<Wallet> LockWalletAsync(MySqlConnection conn, MySqlTransaction tx, int userId)
        {
            await ExecAsync(conn, tx, "INSERT IGNORE INTO Wallets (UserId) VALUES (@U)", ("@U", userId));
            return (await FirstAsync(conn, tx, "SELECT * FROM Wallets WHERE UserId = @U FOR UPDATE", MapWallet, ("@U", userId)))!;
        }

        public static Wallet MapWallet(MySqlDataReader r) => new()
        {
            UserId = I(r, "UserId"), AvailablePoints = I(r, "AvailablePoints"), LockedPoints = I(r, "LockedPoints"),
            LifetimeEarned = I(r, "LifetimeEarned"), LifetimeRedeemed = I(r, "LifetimeRedeemed"),
            LifetimeExpired = I(r, "LifetimeExpired"), LifetimeReversed = I(r, "LifetimeReversed"),
        };

        /// <summary>
        /// Applies a change to a LOCKED wallet, saves it and writes one PointLedger row.
        /// <paramref name="ledgerPoints"/> is the signed amount shown in the history (+credit / −debit).
        /// </summary>
        public static async Task ApplyWalletAsync(MySqlConnection conn, MySqlTransaction tx, Wallet w,
            int availableDelta, int lockedDelta, string entryType, int ledgerPoints, long? batchId,
            string? refType, long? refId, string? note,
            int earned = 0, int redeemed = 0, int expired = 0, int reversed = 0)
        {
            w.AvailablePoints += availableDelta;
            w.LockedPoints += lockedDelta;
            if (w.AvailablePoints < 0 || w.LockedPoints < 0)
                throw new InvalidOperationException($"Wallet {w.UserId} would go negative ({entryType}).");
            w.LifetimeEarned += earned;
            w.LifetimeRedeemed += redeemed;
            w.LifetimeExpired += expired;
            w.LifetimeReversed += reversed;

            await ExecAsync(conn, tx, @"UPDATE Wallets SET AvailablePoints = @A, LockedPoints = @L, LifetimeEarned = @E,
                                        LifetimeRedeemed = @R, LifetimeExpired = @X, LifetimeReversed = @V WHERE UserId = @U",
                ("@A", w.AvailablePoints), ("@L", w.LockedPoints), ("@E", w.LifetimeEarned), ("@R", w.LifetimeRedeemed),
                ("@X", w.LifetimeExpired), ("@V", w.LifetimeReversed), ("@U", w.UserId));

            await ExecAsync(conn, tx, @"INSERT INTO PointLedger (UserId, PointBatchId, EntryType, Points, AvailableAfter, LockedAfter, ReferenceType, ReferenceId, Note)
                                        VALUES (@U, @B, @T, @P, @A, @L, @RT, @RI, @N)",
                ("@U", w.UserId), ("@B", batchId), ("@T", entryType), ("@P", ledgerPoints), ("@A", w.AvailablePoints),
                ("@L", w.LockedPoints), ("@RT", refType), ("@RI", refId), ("@N", note is { Length: > 255 } ? note[..255] : note));
        }

        public static Task<long> InsertBatchAsync(MySqlConnection conn, MySqlTransaction tx, int userId, string sourceType, long? sourceId,
            int points, string status, DateTime creditedAt, DateTime unlockAt, DateTime expiresAt) =>
            InsertAsync(conn, tx, @"INSERT INTO PointBatches (UserId, SourceType, SourceId, PointsEarned, PointsRemaining, Status, CreditedAt, UnlockAt, ExpiresAt)
                                    VALUES (@U, @S, @SI, @P, @P, @St, @C, @UA, @E)",
                ("@U", userId), ("@S", sourceType), ("@SI", sourceId), ("@P", points), ("@St", status),
                ("@C", creditedAt), ("@UA", unlockAt), ("@E", expiresAt));

        public static PointBatch MapBatch(MySqlDataReader r) => new()
        {
            PointBatchId = L(r, "PointBatchId"), UserId = I(r, "UserId"), SourceType = S(r, "SourceType"), SourceId = LN(r, "SourceId"),
            PointsEarned = I(r, "PointsEarned"), PointsRemaining = I(r, "PointsRemaining"), Status = S(r, "Status"),
            CreditedAt = T(r, "CreditedAt"), UnlockAt = T(r, "UnlockAt"), ExpiresAt = T(r, "ExpiresAt"),
        };

        // ── merchant dues ────────────────────────────────────────────────────────

        public static async Task<MerchantLoyaltyAccount?> LockMerchantAsync(MySqlConnection conn, MySqlTransaction tx, int businessId) =>
            await FirstAsync(conn, tx, MerchantSelect + " WHERE a.BusinessId = @B FOR UPDATE OF a", MapMerchant, ("@B", businessId));

        public const string MerchantSelect = @"
            SELECT a.*, b.BusinessName, b.OwnerUserId, b.Status AS BusinessStatus
            FROM MerchantLoyaltyAccounts a INNER JOIN Businesses b ON b.BusinessId = a.BusinessId";

        public static MerchantLoyaltyAccount MapMerchant(MySqlDataReader r) => new()
        {
            BusinessId = I(r, "BusinessId"), BusinessName = S(r, "BusinessName"), OwnerUserId = I(r, "OwnerUserId"),
            BusinessStatus = S(r, "BusinessStatus"), IsEnrolled = B(r, "IsEnrolled"), AmountLimit = D(r, "AmountLimit"),
            SettlementCycleDays = I(r, "SettlementCycleDays"), OutstandingAmount = D(r, "OutstandingAmount"),
            OutstandingSince = TN(r, "OutstandingSince"), LoyaltyStatus = S(r, "LoyaltyStatus"), InactiveReason = SN(r, "InactiveReason"),
            InactiveSince = TN(r, "InactiveSince"), LastSettledAt = TN(r, "LastSettledAt"), CreatedAt = T(r, "CreatedAt"),
        };

        /// <summary>Adds a signed amount to a LOCKED merchant's dues and writes a MerchantLedger row.</summary>
        public static async Task ApplyDuesAsync(MySqlConnection conn, MySqlTransaction tx, MerchantLoyaltyAccount m,
            decimal amount, string entryType, string? refType, long? refId, string? note, DateTime now)
        {
            if (amount == 0) return;
            m.OutstandingAmount = Math.Round(m.OutstandingAmount + amount, 2);
            await ExecAsync(conn, tx, "UPDATE MerchantLoyaltyAccounts SET OutstandingAmount = @O WHERE BusinessId = @B",
                ("@O", m.OutstandingAmount), ("@B", m.BusinessId));
            await ExecAsync(conn, tx, @"INSERT INTO MerchantLedger (BusinessId, EntryType, Amount, BalanceAfter, ReferenceType, ReferenceId, Note, CreatedAt)
                                        VALUES (@B, @T, @A, @Bal, @RT, @RI, @N, @Now)",
                ("@B", m.BusinessId), ("@T", entryType), ("@A", amount), ("@Bal", m.OutstandingAmount),
                ("@RT", refType), ("@RI", refId), ("@N", note is { Length: > 255 } ? note[..255] : note), ("@Now", now));
            await RefreshOutstandingSinceAsync(conn, tx, m, now);
        }

        /// <summary>OutstandingSince = claim time of the oldest unsettled claim that still carries dues.</summary>
        public static async Task RefreshOutstandingSinceAsync(MySqlConnection conn, MySqlTransaction tx, MerchantLoyaltyAccount m, DateTime now)
        {
            DateTime? since = null;
            if (m.OutstandingAmount > 0)
            {
                var o = await ScalarAsync(conn, tx, @"SELECT MIN(ClaimedAt) FROM RewardTransactions
                    WHERE BusinessId = @B AND MerchantSettlementId IS NULL AND MerchantLiability > 0 AND Status <> 'RolledBack'",
                    ("@B", m.BusinessId));
                since = o == null ? m.OutstandingSince ?? now : Convert.ToDateTime(o);
            }
            m.OutstandingSince = since;
            await ExecAsync(conn, tx, "UPDATE MerchantLoyaltyAccounts SET OutstandingSince = @S WHERE BusinessId = @B",
                ("@S", since), ("@B", m.BusinessId));
        }

        /// <summary>
        /// Re-checks the two settlement limits (PDF p.5) and flips Active ⇄ Inactive.
        /// Suspended (set by admin) is never changed automatically. Returns the new status when it changed.
        /// </summary>
        public static async Task<string?> EvaluateMerchantStatusAsync(MySqlConnection conn, MySqlTransaction tx,
            MerchantLoyaltyAccount m, DateTime now, int? actorUserId, string reactivationReason = "Settled")
        {
            if (m.LoyaltyStatus == MerchantStatus.Suspended) return null;

            string? reason = null;
            if (m.OutstandingAmount > 0 && m.OutstandingAmount >= m.AmountLimit) reason = "AmountLimit";
            else if (m.OutstandingAmount > 0 && m.OutstandingSince.HasValue && m.OutstandingSince.Value.AddDays(m.SettlementCycleDays) <= now) reason = "DateLimit";

            var newStatus = reason == null ? MerchantStatus.Active : MerchantStatus.Inactive;
            if (newStatus == m.LoyaltyStatus && (reason == null || reason == m.InactiveReason)) return null;

            var old = m.LoyaltyStatus;
            m.LoyaltyStatus = newStatus;
            m.InactiveReason = reason;
            m.InactiveSince = reason == null ? null : (old == MerchantStatus.Inactive ? m.InactiveSince ?? now : now);
            await ExecAsync(conn, tx, @"UPDATE MerchantLoyaltyAccounts SET LoyaltyStatus = @S, InactiveReason = @R, InactiveSince = @Since WHERE BusinessId = @B",
                ("@S", newStatus), ("@R", reason), ("@Since", m.InactiveSince), ("@B", m.BusinessId));
            await ExecAsync(conn, tx, @"INSERT INTO MerchantStatusHistory (BusinessId, OldStatus, NewStatus, Reason, OutstandingAtChange, ActorUserId, CreatedAt)
                                        VALUES (@B, @O, @N, @R, @Amt, @A, @Now)",
                ("@B", m.BusinessId), ("@O", old), ("@N", newStatus), ("@R", reason ?? reactivationReason),
                ("@Amt", m.OutstandingAmount), ("@A", actorUserId), ("@Now", now));
            return old == newStatus ? null : newStatus;
        }

        // ── claim audit / fraud / admin audit ────────────────────────────────────

        public static Task AddClaimActionAsync(MySqlConnection conn, MySqlTransaction tx, long txnId, string action,
            decimal? oldBill, decimal? newBill, int? oldPoints, int? newPoints, int? actorUserId, string actorType, string? reason, DateTime now) =>
            ExecAsync(conn, tx, @"INSERT INTO RewardTransactionActions (RewardTransactionId, Action, OldBillAmount, NewBillAmount, OldPoints, NewPoints, ActorUserId, ActorType, Reason, CreatedAt)
                                  VALUES (@T, @A, @OB, @NB, @OP, @NP, @U, @AT, @R, @Now)",
                ("@T", txnId), ("@A", action), ("@OB", oldBill), ("@NB", newBill), ("@OP", oldPoints), ("@NP", newPoints),
                ("@U", actorUserId), ("@AT", actorType), ("@R", reason is { Length: > 500 } ? reason[..500] : reason), ("@Now", now));

        public static Task AddFraudFlagAsync(MySqlConnection conn, MySqlTransaction? tx, long? txnId, int? userId, int? businessId,
            string ruleCode, string severity, string details) =>
            ExecAsync(conn, tx, @"INSERT INTO FraudFlags (RewardTransactionId, UserId, BusinessId, RuleCode, Severity, Details)
                                  VALUES (@T, @U, @B, @R, @S, @D)",
                ("@T", txnId), ("@U", userId), ("@B", businessId), ("@R", ruleCode), ("@S", severity),
                ("@D", details.Length > 1000 ? details[..1000] : details));

        public static Task AuditAsync(MySqlConnection conn, MySqlTransaction? tx, int? actorUserId, string actorRole,
            string action, string entityType, string? entityId, object? oldValues, object? newValues, string? ip) =>
            ExecAsync(conn, tx, @"INSERT INTO AuditLogs (ActorUserId, ActorRole, Action, EntityType, EntityId, OldValues, NewValues, IpAddress)
                                  VALUES (@U, @R, @A, @E, @I, @O, @N, @Ip)",
                ("@U", actorUserId), ("@R", actorRole), ("@A", action), ("@E", entityType), ("@I", entityId),
                ("@O", oldValues == null ? null : JsonSerializer.Serialize(oldValues)),
                ("@N", newValues == null ? null : JsonSerializer.Serialize(newValues)), ("@Ip", ip));
    }
}

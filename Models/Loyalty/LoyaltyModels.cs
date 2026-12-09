namespace Connect_Guru.Models.Loyalty
{
    // Entities for the loyalty & rewards platform (Database/Migrations/004_loyalty_rewards.sql).
    // Customers = Users, merchants = Businesses.

    public static class ClaimStatus
    {
        public const string Pending      = "Pending";
        public const string Approved     = "Approved";
        public const string AutoApproved = "AutoApproved";
        public const string Corrected    = "Corrected";
        public const string RolledBack   = "RolledBack";
        public const string Rejected     = "Rejected";
        public static readonly string[] All = { Pending, Approved, AutoApproved, Corrected, RolledBack, Rejected };
        /// <summary>Statuses a merchant/admin may still act on (inside the action window).</summary>
        public static readonly string[] Actionable = { Pending, Approved, Corrected };
    }

    public static class BatchStatus
    {
        public const string Locked = "Locked", Available = "Available", Consumed = "Consumed", Reversed = "Reversed", Expired = "Expired";
    }

    public static class MerchantStatus
    {
        public const string Active = "Active", Inactive = "Inactive", Suspended = "Suspended";
    }

    public static class RedemptionStatus
    {
        public const string Confirmed = "Confirmed", Fulfilled = "Fulfilled", Cancelled = "Cancelled", Refunded = "Refunded";
    }

    public static class FulfilmentType
    {
        public const string VoucherCode = "VoucherCode", Physical = "Physical", PartnerRedeem = "PartnerRedeem", Digital = "Digital";
        public static readonly string[] All = { VoucherCode, Physical, PartnerRedeem, Digital };
    }

    public static class SettlementStatus
    {
        public const string Created = "Created", Paid = "Paid", Failed = "Failed", Cancelled = "Cancelled";
    }

    public static class TicketStatus
    {
        public const string Open = "Open", InProgress = "InProgress", Resolved = "Resolved", Closed = "Closed";
        public static readonly string[] All = { Open, InProgress, Resolved, Closed };
    }

    /// <summary>Typed view of the LoyaltySettings key/value table.</summary>
    public class LoyaltyConfig
    {
        public int PointLockHours { get; set; } = 48;
        public int MerchantActionWindowHours { get; set; } = 48;
        public int AutoApproveAfterHours { get; set; } = 48;
        public int PointExpiryMonths { get; set; } = 3;
        public int ExpiryReminderDays { get; set; } = 7;
        public decimal PointValueInRupees { get; set; } = 0.10m;
        public decimal MinBillAmount { get; set; } = 1m;
        public int MaxClaimsPerUserPerMerchantPerDay { get; set; } = 3;
        public decimal DefaultMerchantAmountLimit { get; set; } = 2000m;
        public int DefaultSettlementCycleDays { get; set; } = 7;
        public bool ScratchCardEnabled { get; set; } = true;

        /// <summary>The merchant can act until this many hours after a claim (window, capped by auto-approval).</summary>
        public int EffectiveActionHours => Math.Max(1, Math.Min(MerchantActionWindowHours, AutoApproveAfterHours));

        /// <summary>Points never unlock while the merchant can still roll the claim back.</summary>
        public int EffectiveLockHours => Math.Max(PointLockHours, EffectiveActionHours);
    }

    public class LoyaltySetting
    {
        public string SettingKey { get; set; } = "";
        public string SettingValue { get; set; } = "";
        public string? Description { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class RewardRule
    {
        public int RewardRuleId { get; set; }
        public string RuleName { get; set; } = "";
        public string Scope { get; set; } = "Global";
        public int? CategoryId { get; set; }
        public string? CategoryName { get; set; }
        public int? BusinessId { get; set; }
        public string? BusinessName { get; set; }
        public decimal PointsPerRupee { get; set; }
        public int? MaxPointsPerClaim { get; set; }
        public decimal? MinBillAmount { get; set; }
        public decimal? CommissionPercent { get; set; }
        public DateTime? ValidFrom { get; set; }
        public DateTime? ValidTo { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class MerchantLoyaltyAccount
    {
        public int BusinessId { get; set; }
        public string BusinessName { get; set; } = "";
        public int OwnerUserId { get; set; }
        public string BusinessStatus { get; set; } = "";
        public bool IsEnrolled { get; set; }
        public decimal AmountLimit { get; set; }
        public int SettlementCycleDays { get; set; }
        public decimal OutstandingAmount { get; set; }
        public DateTime? OutstandingSince { get; set; }
        public string LoyaltyStatus { get; set; } = MerchantStatus.Active;
        public string? InactiveReason { get; set; }
        public DateTime? InactiveSince { get; set; }
        public DateTime? LastSettledAt { get; set; }
        public DateTime CreatedAt { get; set; }

        public decimal RoomLeft => Math.Max(0, AmountLimit - OutstandingAmount);
        public DateTime? DueBy => OutstandingSince?.AddDays(SettlementCycleDays);
    }

    public class MerchantQrCode
    {
        public int QrCodeId { get; set; }
        public int BusinessId { get; set; }
        public string QrToken { get; set; } = "";
        public string? Label { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? RevokedAt { get; set; }
    }

    public class RewardTransaction
    {
        public long RewardTransactionId { get; set; }
        public string TxnRef { get; set; } = "";
        public int UserId { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerPhone { get; set; }
        public int BusinessId { get; set; }
        public string? BusinessName { get; set; }
        public int? QrCodeId { get; set; }
        public decimal BillAmount { get; set; }
        public decimal OriginalBillAmount { get; set; }
        public string? BillNumber { get; set; }
        public string? BillImageUrl { get; set; }
        public int Points { get; set; }
        public int OriginalPoints { get; set; }
        public int? RewardRuleId { get; set; }
        public decimal PointsPerRupeeApplied { get; set; }
        public decimal? CommissionPercentApplied { get; set; }
        public decimal MerchantLiability { get; set; }
        public string Status { get; set; } = ClaimStatus.Pending;
        public DateTime ClaimedAt { get; set; }
        public DateTime LockUntil { get; set; }
        public DateTime ActionDeadline { get; set; }
        public DateTime? ActionedAt { get; set; }
        public int? ActionedByUserId { get; set; }
        public string? ActionReason { get; set; }
        public DateTime? AutoApprovedAt { get; set; }
        public long? MerchantSettlementId { get; set; }
        public string? DeviceId { get; set; }
        public string? IpAddress { get; set; }
    }

    public class RewardTransactionAction
    {
        public long ActionId { get; set; }
        public long RewardTransactionId { get; set; }
        public string Action { get; set; } = "";
        public decimal? OldBillAmount { get; set; }
        public decimal? NewBillAmount { get; set; }
        public int? OldPoints { get; set; }
        public int? NewPoints { get; set; }
        public int? ActorUserId { get; set; }
        public string? ActorName { get; set; }
        public string ActorType { get; set; } = "";
        public string? Reason { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class Wallet
    {
        public int UserId { get; set; }
        public int AvailablePoints { get; set; }
        public int LockedPoints { get; set; }
        public int LifetimeEarned { get; set; }
        public int LifetimeRedeemed { get; set; }
        public int LifetimeExpired { get; set; }
        public int LifetimeReversed { get; set; }
    }

    public class PointBatch
    {
        public long PointBatchId { get; set; }
        public int UserId { get; set; }
        public string SourceType { get; set; } = "";
        public long? SourceId { get; set; }
        public int PointsEarned { get; set; }
        public int PointsRemaining { get; set; }
        public string Status { get; set; } = BatchStatus.Locked;
        public DateTime CreditedAt { get; set; }
        public DateTime UnlockAt { get; set; }
        public DateTime ExpiresAt { get; set; }
    }

    public class PointLedgerEntry
    {
        public long PointLedgerId { get; set; }
        public int UserId { get; set; }
        public long? PointBatchId { get; set; }
        public string EntryType { get; set; } = "";
        public int Points { get; set; }
        public int AvailableAfter { get; set; }
        public int LockedAfter { get; set; }
        public string? ReferenceType { get; set; }
        public long? ReferenceId { get; set; }
        public string? Note { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class ScratchCard
    {
        public long ScratchCardId { get; set; }
        public int UserId { get; set; }
        public long? RewardTransactionId { get; set; }
        public string? BusinessName { get; set; }
        public int BonusPoints { get; set; }
        public string Status { get; set; } = "Unscratched";
        public DateTime CreatedAt { get; set; }
        public DateTime? ScratchedAt { get; set; }
        public DateTime? ExpiresAt { get; set; }
    }

    public class RewardCategory
    {
        public int RewardCategoryId { get; set; }
        public string Name { get; set; } = "";
        public string? IconUrl { get; set; }
        public int DisplayOrder { get; set; }
        public bool IsActive { get; set; }
        public int ItemCount { get; set; }
    }

    public class RewardItem
    {
        public int RewardItemId { get; set; }
        public int RewardCategoryId { get; set; }
        public string? CategoryName { get; set; }
        public int? PartnerBusinessId { get; set; }
        public string? PartnerName { get; set; }
        public string Title { get; set; } = "";
        public string? Description { get; set; }
        public string? ImageUrl { get; set; }
        public int PointsCost { get; set; }
        public decimal? MrpAmount { get; set; }
        public string FulfilmentType { get; set; } = Loyalty.FulfilmentType.VoucherCode;
        public int? StockQuantity { get; set; }
        public int? PerUserLimit { get; set; }
        public DateTime? ValidFrom { get; set; }
        public DateTime? ValidTo { get; set; }
        public string? Terms { get; set; }
        public int DisplayOrder { get; set; }
        public bool IsActive { get; set; }
        /// <summary>Unassigned voucher codes (only meaningful for VoucherCode items).</summary>
        public int CodesAvailable { get; set; }
        public int RedeemedCount { get; set; }

        /// <summary>How many can still be redeemed; null = unlimited.</summary>
        public int? Remaining => FulfilmentType == Loyalty.FulfilmentType.VoucherCode
            ? (StockQuantity.HasValue ? Math.Min(StockQuantity.Value, CodesAvailable) : CodesAvailable)
            : StockQuantity;
    }

    public class Redemption
    {
        public long RedemptionId { get; set; }
        public string RedemptionRef { get; set; } = "";
        public int UserId { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerPhone { get; set; }
        public int RewardItemId { get; set; }
        public string? RewardTitle { get; set; }
        public string? RewardImageUrl { get; set; }
        public string? FulfilmentType { get; set; }
        public int Quantity { get; set; }
        public int PointsSpent { get; set; }
        public string Status { get; set; } = RedemptionStatus.Confirmed;
        public string? DeliveryName { get; set; }
        public string? DeliveryPhone { get; set; }
        public string? DeliveryAddress { get; set; }
        public DateTime? FulfilledAt { get; set; }
        public DateTime? CancelledAt { get; set; }
        public string? CancelReason { get; set; }
        public DateTime CreatedAt { get; set; }
        public List<VoucherCodeView> Codes { get; set; } = new();
    }

    public class VoucherCodeView
    {
        public string Code { get; set; } = "";
        public string? Pin { get; set; }
        public DateTime? ExpiresAt { get; set; }
    }

    public class MerchantSettlement
    {
        public long MerchantSettlementId { get; set; }
        public string SettlementRef { get; set; } = "";
        public int BusinessId { get; set; }
        public string? BusinessName { get; set; }
        public decimal Amount { get; set; }
        public int TransactionCount { get; set; }
        public DateTime? PeriodFrom { get; set; }
        public DateTime? PeriodTo { get; set; }
        public string Status { get; set; } = SettlementStatus.Created;
        public string PaymentGateway { get; set; } = "Razorpay";
        public string? GatewayOrderId { get; set; }
        public string? GatewayPaymentId { get; set; }
        public DateTime? PaidAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class MerchantLedgerEntry
    {
        public long MerchantLedgerId { get; set; }
        public int BusinessId { get; set; }
        public string EntryType { get; set; } = "";
        public decimal Amount { get; set; }
        public decimal BalanceAfter { get; set; }
        public string? ReferenceType { get; set; }
        public long? ReferenceId { get; set; }
        public string? Note { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class MerchantStatusChange
    {
        public long MerchantStatusHistoryId { get; set; }
        public int BusinessId { get; set; }
        public string? OldStatus { get; set; }
        public string NewStatus { get; set; } = "";
        public string Reason { get; set; } = "";
        public decimal? OutstandingAtChange { get; set; }
        public int? ActorUserId { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class FraudFlag
    {
        public long FraudFlagId { get; set; }
        public long? RewardTransactionId { get; set; }
        public string? TxnRef { get; set; }
        public int? UserId { get; set; }
        public string? CustomerName { get; set; }
        public int? BusinessId { get; set; }
        public string? BusinessName { get; set; }
        public string RuleCode { get; set; } = "";
        public string Severity { get; set; } = "Medium";
        public string? Details { get; set; }
        public string Status { get; set; } = "Open";
        public int? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class AuditLog
    {
        public long AuditLogId { get; set; }
        public int? ActorUserId { get; set; }
        public string? ActorName { get; set; }
        public string? ActorRole { get; set; }
        public string Action { get; set; } = "";
        public string EntityType { get; set; } = "";
        public string? EntityId { get; set; }
        public string? OldValues { get; set; }
        public string? NewValues { get; set; }
        public string? IpAddress { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class SupportTicket
    {
        public long SupportTicketId { get; set; }
        public string TicketRef { get; set; } = "";
        public int UserId { get; set; }
        public string? UserName { get; set; }
        public string? UserPhone { get; set; }
        public int? BusinessId { get; set; }
        public string? BusinessName { get; set; }
        public long? RewardTransactionId { get; set; }
        public string? TxnRef { get; set; }
        public long? RedemptionId { get; set; }
        public string? RedemptionRef { get; set; }
        public string Category { get; set; } = "General";
        public string Subject { get; set; } = "";
        public string Status { get; set; } = TicketStatus.Open;
        public string Priority { get; set; } = "Normal";
        public int? AssignedToUserId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public DateTime? ClosedAt { get; set; }
        public int MessageCount { get; set; }
        public List<SupportTicketMessage> Messages { get; set; } = new();
    }

    public class SupportTicketMessage
    {
        public long SupportTicketMessageId { get; set; }
        public long SupportTicketId { get; set; }
        public int? SenderUserId { get; set; }
        public string? SenderName { get; set; }
        public string SenderType { get; set; } = "";
        public string Message { get; set; } = "";
        public string? AttachmentUrl { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}

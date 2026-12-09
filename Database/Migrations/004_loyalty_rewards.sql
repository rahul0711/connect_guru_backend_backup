-- =====================================================================================
-- Connect Guru — Migration 004: Loyalty & Rewards platform (from Connect_Guru_Visual_Project_Brief.pdf)
-- Target: MySQL 8+/9.x, database ConnectGuru_MobileDatabase
--
-- ADDITIVE ONLY: creates new tables. Existing tables are NOT changed.
--   Reused as-is:  Users (= customers), Businesses (= merchants), Categories (merchant category),
--                  Notifications (in-app alerts), Roles/UserRoles (User / Business / Admin).
-- Safe to re-run: every CREATE uses IF NOT EXISTS, seed rows use INSERT IGNORE.
-- Rollback: 004_loyalty_rewards_rollback.sql
--
-- Values the PDF leaves "to define in BRD/SRS" are seeded as clearly-marked PLACEHOLDERS
-- (point formula, commission %, point→rupee value). Change them in LoyaltySettings / RewardRules.
-- =====================================================================================

SET NAMES utf8mb4;

-- -------------------------------------------------------------------------------------
-- A. CONFIGURATION
-- -------------------------------------------------------------------------------------

-- A1. Global rules (PDF p.4, p.6, p.10). Key/value so admin can change without code.
CREATE TABLE IF NOT EXISTS LoyaltySettings (
    SettingKey    VARCHAR(80)  NOT NULL,
    SettingValue  VARCHAR(255) NOT NULL,
    Description   VARCHAR(500) NULL,
    UpdatedBy     INT          NULL,
    UpdatedAt     DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (SettingKey)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

INSERT IGNORE INTO LoyaltySettings (SettingKey, SettingValue, Description) VALUES
('PointLockHours',              '48',   'Points stay locked (not redeemable) for this many hours after a claim. PDF: 48 h (final).'),
('MerchantActionWindowHours',   '48',   'Merchant can review / correct / roll back a claim within this window. PDF: 48 h (final).'),
('AutoApproveAfterHours',       '48',   'Claims with no merchant action are auto-approved after this. PDF: 48 h (final).'),
('PointExpiryMonths',           '3',    'Each point batch expires this many months after its credit date. PDF: 3 months (final).'),
('ExpiryReminderDays',          '7',    'Send "points expiring soon" reminder this many days before expiry. PLACEHOLDER (PDF: notification logic TBD).'),
('PointValueInRupees',          '0.10', 'Rupee value of 1 point when redeeming. PLACEHOLDER (PDF: point-to-rupee formula TBD).'),
('MinBillAmount',               '1',    'Smallest bill amount that can earn points. PLACEHOLDER.'),
('MaxClaimsPerUserPerMerchantPerDay', '3', 'Duplicate-claim / fraud guard. PLACEHOLDER (PDF: fraud checks TBD).'),
('DefaultMerchantAmountLimit',  '2000', 'Default outstanding-dues cap for a new merchant (₹). PDF example: ₹2,000.'),
('DefaultSettlementCycleDays',  '7',    'Default settlement cycle for a new merchant. PDF example: 7 days.'),
('ScratchCardEnabled',          '1',    'Digital scratch card bonus on/off (PDF p.6 gamification).');

-- A2. Reward formula (PDF p.9 "Reward formula management", p.10 "Commission % by merchant category").
--     Most specific active rule wins: Business rule > Category rule > Global rule.
--     PointsPerRupee 0.20 reproduces the PDF example (₹1,000 → 200 points).
CREATE TABLE IF NOT EXISTS RewardRules (
    RewardRuleId       INT           NOT NULL AUTO_INCREMENT,
    RuleName           VARCHAR(150)  NOT NULL,
    Scope              VARCHAR(20)   NOT NULL DEFAULT 'Global',   -- Global | Category | Business
    CategoryId         INT           NULL,
    BusinessId         INT           NULL,
    PointsPerRupee     DECIMAL(10,4) NOT NULL,                    -- points earned per ₹1 of bill
    MaxPointsPerClaim  INT           NULL,                        -- cap per claim (NULL = no cap)
    MinBillAmount      DECIMAL(12,2) NULL,
    CommissionPercent  DECIMAL(5,2)  NULL,                        -- % of bill the merchant owes CG
    ValidFrom          DATETIME      NULL,
    ValidTo            DATETIME      NULL,
    IsActive           TINYINT(1)    NOT NULL DEFAULT 1,
    CreatedBy          INT           NULL,
    CreatedAt          DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt          DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (RewardRuleId),
    KEY IX_RewardRules_Lookup (IsActive, Scope, BusinessId, CategoryId),
    CONSTRAINT FK_RewardRules_Category FOREIGN KEY (CategoryId) REFERENCES Categories (CategoryId) ON DELETE CASCADE,
    CONSTRAINT FK_RewardRules_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE,
    CONSTRAINT CK_RewardRules_Points CHECK (PointsPerRupee >= 0),
    CONSTRAINT CK_RewardRules_Commission CHECK (CommissionPercent IS NULL OR (CommissionPercent >= 0 AND CommissionPercent <= 100))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

INSERT INTO RewardRules (RuleName, Scope, PointsPerRupee, CommissionPercent, IsActive)
SELECT 'Default (PLACEHOLDER — confirm in BRD)', 'Global', 0.2000, 5.00, 1
WHERE NOT EXISTS (SELECT 1 FROM RewardRules WHERE Scope = 'Global');

-- -------------------------------------------------------------------------------------
-- B. MERCHANT SIDE (PDF p.5 settlement rules, p.9 merchant portal)
-- -------------------------------------------------------------------------------------

-- B1. One row per merchant (Businesses) that joins the loyalty programme.
--     Holds the two limits and the current dues. Status flips to Inactive when a limit is hit
--     and back to Active after settlement (PDF p.5).
CREATE TABLE IF NOT EXISTS MerchantLoyaltyAccounts (
    BusinessId          INT           NOT NULL,
    IsEnrolled          TINYINT(1)    NOT NULL DEFAULT 1,
    AmountLimit         DECIMAL(12,2) NOT NULL DEFAULT 2000.00,   -- max outstanding dues (₹)
    SettlementCycleDays INT           NOT NULL DEFAULT 7,         -- date limit
    OutstandingAmount   DECIMAL(12,2) NOT NULL DEFAULT 0.00,      -- cached; truth = MerchantLedger
    OutstandingSince    DATETIME      NULL,                       -- oldest unsettled liability (for date limit)
    LoyaltyStatus       VARCHAR(20)   NOT NULL DEFAULT 'Active',  -- Active | Inactive | Suspended
    InactiveReason      VARCHAR(30)   NULL,                       -- AmountLimit | DateLimit | Admin
    InactiveSince       DATETIME      NULL,
    LastSettledAt       DATETIME      NULL,
    CreatedAt           DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt           DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (BusinessId),
    KEY IX_MerchantLoyaltyAccounts_Status (LoyaltyStatus),
    CONSTRAINT FK_MerchantLoyaltyAccounts_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE,
    CONSTRAINT CK_MerchantLoyaltyAccounts_Limits CHECK (AmountLimit >= 0 AND SettlementCycleDays > 0)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- B2. Merchant QR codes (PDF p.3 "scans the merchant QR", p.9 "merchant profile and QR").
--     QrToken is the random value printed in the QR; a merchant can have several (counters) and rotate them.
CREATE TABLE IF NOT EXISTS MerchantQrCodes (
    QrCodeId    INT          NOT NULL AUTO_INCREMENT,
    BusinessId  INT          NOT NULL,
    QrToken     VARCHAR(64)  NOT NULL,
    Label       VARCHAR(100) NULL,                -- e.g. "Counter 1"
    IsActive    TINYINT(1)   NOT NULL DEFAULT 1,
    CreatedAt   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    RevokedAt   DATETIME     NULL,
    PRIMARY KEY (QrCodeId),
    UNIQUE KEY UX_MerchantQrCodes_Token (QrToken),
    KEY IX_MerchantQrCodes_Business (BusinessId),
    CONSTRAINT FK_MerchantQrCodes_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- C. REWARD CLAIMS (PDF p.3 journey, p.4 timeline, p.8 rollback)
-- -------------------------------------------------------------------------------------

-- C1. Every "Get Rewards" claim. Merchant approves / corrects / rolls back within 48 h,
--     otherwise the system auto-approves (Status = AutoApproved).
CREATE TABLE IF NOT EXISTS RewardTransactions (
    RewardTransactionId   BIGINT        NOT NULL AUTO_INCREMENT,
    TxnRef                VARCHAR(30)   NOT NULL,                  -- shown to users, e.g. CG-20261204-000123
    UserId                INT           NOT NULL,                  -- customer
    BusinessId            INT           NOT NULL,                  -- merchant
    QrCodeId              INT           NULL,
    ClientRequestId       VARCHAR(64)   NULL,                      -- sent by the app; blocks double-tap duplicates
    BillAmount            DECIMAL(12,2) NOT NULL,                  -- current (possibly corrected) amount
    OriginalBillAmount    DECIMAL(12,2) NOT NULL,                  -- amount the customer entered
    BillNumber            VARCHAR(60)   NULL,                      -- optional, for fraud checks
    BillImageUrl          VARCHAR(500)  NULL,                      -- optional photo of the bill
    Points                INT           NOT NULL,                  -- current points for this claim
    OriginalPoints        INT           NOT NULL,                  -- points shown at claim time
    RewardRuleId          INT           NULL,
    PointsPerRupeeApplied DECIMAL(10,4) NOT NULL,
    CommissionPercentApplied DECIMAL(5,2) NULL,
    MerchantLiability     DECIMAL(12,2) NOT NULL DEFAULT 0.00,     -- what the merchant owes CG for this claim
    Status                VARCHAR(20)   NOT NULL DEFAULT 'Pending',-- Pending | Approved | AutoApproved | Corrected | RolledBack | Rejected
    ClaimedAt             DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    LockUntil             DATETIME      NOT NULL,                  -- ClaimedAt + PointLockHours
    ActionDeadline        DATETIME      NOT NULL,                  -- ClaimedAt + MerchantActionWindowHours
    ActionedAt            DATETIME      NULL,
    ActionedByUserId      INT           NULL,                      -- merchant / admin who acted
    ActionReason          VARCHAR(500)  NULL,
    AutoApprovedAt        DATETIME      NULL,
    MerchantSettlementId  BIGINT        NULL,                      -- set when the liability is settled
    DeviceId              VARCHAR(100)  NULL,
    IpAddress             VARCHAR(45)   NULL,
    Latitude              DECIMAL(10,8) NULL,
    Longitude             DECIMAL(11,8) NULL,
    UpdatedAt             DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (RewardTransactionId),
    UNIQUE KEY UX_RewardTransactions_TxnRef (TxnRef),
    UNIQUE KEY UX_RewardTransactions_ClientRequest (UserId, ClientRequestId),
    KEY IX_RewardTransactions_Merchant_Status (BusinessId, Status, ClaimedAt),
    KEY IX_RewardTransactions_User (UserId, ClaimedAt),
    KEY IX_RewardTransactions_AutoApprove (Status, ActionDeadline),
    KEY IX_RewardTransactions_Settlement (MerchantSettlementId),
    CONSTRAINT FK_RewardTransactions_User     FOREIGN KEY (UserId)     REFERENCES Users (UserId),
    CONSTRAINT FK_RewardTransactions_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId),
    CONSTRAINT FK_RewardTransactions_Qr       FOREIGN KEY (QrCodeId)   REFERENCES MerchantQrCodes (QrCodeId) ON DELETE SET NULL,
    CONSTRAINT FK_RewardTransactions_Rule     FOREIGN KEY (RewardRuleId) REFERENCES RewardRules (RewardRuleId) ON DELETE SET NULL,
    CONSTRAINT CK_RewardTransactions_Amounts CHECK (BillAmount >= 0 AND OriginalBillAmount > 0 AND Points >= 0 AND OriginalPoints >= 0)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- C2. Audit trail of every action on a claim (PDF p.8 "full audit trail").
CREATE TABLE IF NOT EXISTS RewardTransactionActions (
    ActionId             BIGINT        NOT NULL AUTO_INCREMENT,
    RewardTransactionId  BIGINT        NOT NULL,
    Action               VARCHAR(20)   NOT NULL,   -- Created | Approved | Corrected | RolledBack | Rejected | AutoApproved | Unlocked
    OldBillAmount        DECIMAL(12,2) NULL,
    NewBillAmount        DECIMAL(12,2) NULL,
    OldPoints            INT           NULL,
    NewPoints            INT           NULL,
    ActorUserId          INT           NULL,       -- NULL = system job
    ActorType            VARCHAR(20)   NOT NULL,   -- Customer | Merchant | Admin | System
    Reason               VARCHAR(500)  NULL,
    CreatedAt            DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (ActionId),
    KEY IX_RewardTransactionActions_Txn (RewardTransactionId, CreatedAt),
    CONSTRAINT FK_RewardTransactionActions_Txn FOREIGN KEY (RewardTransactionId) REFERENCES RewardTransactions (RewardTransactionId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- D. CUSTOMER WALLET (PDF p.6 wallet & point lifecycle)
-- -------------------------------------------------------------------------------------

-- D1. Wallet summary per customer — the three numbers on the wallet screen (cached; truth = PointBatches/PointLedger).
CREATE TABLE IF NOT EXISTS Wallets (
    UserId            INT      NOT NULL,
    AvailablePoints   INT      NOT NULL DEFAULT 0,
    LockedPoints      INT      NOT NULL DEFAULT 0,
    LifetimeEarned    INT      NOT NULL DEFAULT 0,
    LifetimeRedeemed  INT      NOT NULL DEFAULT 0,
    LifetimeExpired   INT      NOT NULL DEFAULT 0,
    LifetimeReversed  INT      NOT NULL DEFAULT 0,
    CreatedAt         DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt         DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (UserId),
    CONSTRAINT FK_Wallets_User FOREIGN KEY (UserId) REFERENCES Users (UserId) ON DELETE CASCADE,
    CONSTRAINT CK_Wallets_NonNegative CHECK (AvailablePoints >= 0 AND LockedPoints >= 0)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- D2. Point batches ("each point batch expires 3 months from credit date").
--     Redemption consumes the oldest-expiring Available batches first.
CREATE TABLE IF NOT EXISTS PointBatches (
    PointBatchId      BIGINT      NOT NULL AUTO_INCREMENT,
    UserId            INT         NOT NULL,
    SourceType        VARCHAR(20) NOT NULL,     -- Purchase | ScratchCard | Bonus | Refund | Adjustment
    SourceId          BIGINT      NULL,         -- e.g. RewardTransactionId / ScratchCardId / RedemptionId
    PointsEarned      INT         NOT NULL,
    PointsRemaining   INT         NOT NULL,
    Status            VARCHAR(20) NOT NULL DEFAULT 'Locked',  -- Locked | Available | Consumed | Reversed | Expired
    CreditedAt        DATETIME    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UnlockAt          DATETIME    NOT NULL,     -- CreditedAt + 48 h (bonus/refund batches may unlock immediately)
    ExpiresAt         DATETIME    NOT NULL,     -- CreditedAt + 3 months
    ExpiryRemindedAt  DATETIME    NULL,
    PRIMARY KEY (PointBatchId),
    KEY IX_PointBatches_User_Status_Expiry (UserId, Status, ExpiresAt),
    KEY IX_PointBatches_Unlock (Status, UnlockAt),
    KEY IX_PointBatches_Expire (Status, ExpiresAt),
    KEY IX_PointBatches_Source (SourceType, SourceId),
    CONSTRAINT FK_PointBatches_User FOREIGN KEY (UserId) REFERENCES Users (UserId) ON DELETE CASCADE,
    CONSTRAINT CK_PointBatches_Points CHECK (PointsEarned >= 0 AND PointsRemaining >= 0 AND PointsRemaining <= PointsEarned)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- D3. Immutable points ledger — every + / − with the balance after it ("Recent Transactions" list, audits).
CREATE TABLE IF NOT EXISTS PointLedger (
    PointLedgerId   BIGINT       NOT NULL AUTO_INCREMENT,
    UserId          INT          NOT NULL,
    PointBatchId    BIGINT       NULL,
    EntryType       VARCHAR(20)  NOT NULL,    -- Credit | Unlock | Redeem | Reversal | Correction | Expiry | Refund | Bonus | Adjustment
    Points          INT          NOT NULL,    -- + credit / − debit
    AvailableAfter  INT          NOT NULL,
    LockedAfter     INT          NOT NULL,
    ReferenceType   VARCHAR(30)  NULL,        -- RewardTransaction | Redemption | ScratchCard | Admin
    ReferenceId     BIGINT       NULL,
    Note            VARCHAR(255) NULL,
    CreatedAt       DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (PointLedgerId),
    KEY IX_PointLedger_User (UserId, CreatedAt),
    KEY IX_PointLedger_Reference (ReferenceType, ReferenceId),
    CONSTRAINT FK_PointLedger_User  FOREIGN KEY (UserId)       REFERENCES Users (UserId) ON DELETE CASCADE,
    CONSTRAINT FK_PointLedger_Batch FOREIGN KEY (PointBatchId) REFERENCES PointBatches (PointBatchId) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- D4. Digital scratch card bonus (PDF p.6 gamification: "195 points + 5 bonus points").
CREATE TABLE IF NOT EXISTS ScratchCards (
    ScratchCardId        BIGINT      NOT NULL AUTO_INCREMENT,
    UserId               INT         NOT NULL,
    RewardTransactionId  BIGINT      NULL,      -- the purchase that earned the card
    BonusPoints          INT         NOT NULL,
    Status               VARCHAR(20) NOT NULL DEFAULT 'Unscratched',  -- Unscratched | Scratched | Expired | Cancelled
    PointBatchId         BIGINT      NULL,      -- batch created when scratched
    CreatedAt            DATETIME    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    ScratchedAt          DATETIME    NULL,
    ExpiresAt            DATETIME    NULL,
    PRIMARY KEY (ScratchCardId),
    KEY IX_ScratchCards_User (UserId, Status),
    CONSTRAINT FK_ScratchCards_User  FOREIGN KEY (UserId) REFERENCES Users (UserId) ON DELETE CASCADE,
    CONSTRAINT FK_ScratchCards_Txn   FOREIGN KEY (RewardTransactionId) REFERENCES RewardTransactions (RewardTransactionId) ON DELETE SET NULL,
    CONSTRAINT FK_ScratchCards_Batch FOREIGN KEY (PointBatchId) REFERENCES PointBatches (PointBatchId) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- E. REDEMPTION MARKETPLACE (PDF p.7)
-- -------------------------------------------------------------------------------------

-- E1. The six reward categories (Movie tickets, Food & dining, Gift vouchers, Products, Lifestyle, Experiences).
CREATE TABLE IF NOT EXISTS RewardCategories (
    RewardCategoryId  INT          NOT NULL AUTO_INCREMENT,
    Name              VARCHAR(100) NOT NULL,
    IconUrl           VARCHAR(500) NULL,
    DisplayOrder      INT          NOT NULL DEFAULT 0,
    IsActive          TINYINT(1)   NOT NULL DEFAULT 1,
    CreatedAt         DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (RewardCategoryId),
    UNIQUE KEY UX_RewardCategories_Name (Name)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

INSERT IGNORE INTO RewardCategories (Name, DisplayOrder) VALUES
('Movie Tickets', 1), ('Food & Dining', 2), ('Gift Vouchers', 3),
('Products & Merchandise', 4), ('Lifestyle Services', 5), ('Experiences', 6);

-- E2. Rewards customers can buy with points.
CREATE TABLE IF NOT EXISTS RewardItems (
    RewardItemId       INT           NOT NULL AUTO_INCREMENT,
    RewardCategoryId   INT           NOT NULL,
    PartnerBusinessId  INT           NULL,             -- if a CG merchant supplies it
    Title              VARCHAR(200)  NOT NULL,
    Description        TEXT          NULL,
    ImageUrl           VARCHAR(500)  NULL,
    PointsCost         INT           NOT NULL,
    MrpAmount          DECIMAL(12,2) NULL,             -- face value, for display
    FulfilmentType     VARCHAR(20)   NOT NULL DEFAULT 'VoucherCode',  -- VoucherCode | Physical | PartnerRedeem | Digital
    StockQuantity      INT           NULL,             -- NULL = unlimited
    PerUserLimit       INT           NULL,
    ValidFrom          DATETIME      NULL,
    ValidTo            DATETIME      NULL,
    Terms              TEXT          NULL,
    DisplayOrder       INT           NOT NULL DEFAULT 0,
    IsActive           TINYINT(1)    NOT NULL DEFAULT 1,
    CreatedBy          INT           NULL,
    CreatedAt          DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt          DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (RewardItemId),
    KEY IX_RewardItems_Category (RewardCategoryId, IsActive, DisplayOrder),
    CONSTRAINT FK_RewardItems_Category FOREIGN KEY (RewardCategoryId) REFERENCES RewardCategories (RewardCategoryId),
    CONSTRAINT FK_RewardItems_Partner  FOREIGN KEY (PartnerBusinessId) REFERENCES Businesses (BusinessId) ON DELETE SET NULL,
    CONSTRAINT CK_RewardItems_Points CHECK (PointsCost > 0 AND (StockQuantity IS NULL OR StockQuantity >= 0))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- E3. Customer redemptions (points spent on a reward).
CREATE TABLE IF NOT EXISTS Redemptions (
    RedemptionId     BIGINT        NOT NULL AUTO_INCREMENT,
    RedemptionRef    VARCHAR(30)   NOT NULL,
    UserId           INT           NOT NULL,
    RewardItemId     INT           NOT NULL,
    Quantity         INT           NOT NULL DEFAULT 1,
    PointsSpent      INT           NOT NULL,
    Status           VARCHAR(20)   NOT NULL DEFAULT 'Confirmed', -- Confirmed | Fulfilled | Cancelled | Refunded
    DeliveryName     VARCHAR(150)  NULL,
    DeliveryPhone    VARCHAR(20)   NULL,
    DeliveryAddress  VARCHAR(500)  NULL,
    FulfilledAt      DATETIME      NULL,
    CancelledAt      DATETIME      NULL,
    CancelReason     VARCHAR(500)  NULL,
    CreatedAt        DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt        DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (RedemptionId),
    UNIQUE KEY UX_Redemptions_Ref (RedemptionRef),
    KEY IX_Redemptions_User (UserId, CreatedAt),
    KEY IX_Redemptions_Status (Status, CreatedAt),
    CONSTRAINT FK_Redemptions_User FOREIGN KEY (UserId) REFERENCES Users (UserId),
    CONSTRAINT FK_Redemptions_Item FOREIGN KEY (RewardItemId) REFERENCES RewardItems (RewardItemId),
    CONSTRAINT CK_Redemptions_Points CHECK (Quantity > 0 AND PointsSpent > 0)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- E4. Which batches paid for a redemption (so a cancelled redemption refunds into the right batches, oldest-expiry first).
CREATE TABLE IF NOT EXISTS RedemptionBatchAllocations (
    RedemptionId  BIGINT NOT NULL,
    PointBatchId  BIGINT NOT NULL,
    Points        INT    NOT NULL,
    PRIMARY KEY (RedemptionId, PointBatchId),
    KEY IX_RedemptionBatchAllocations_Batch (PointBatchId),
    CONSTRAINT FK_RBA_Redemption FOREIGN KEY (RedemptionId) REFERENCES Redemptions (RedemptionId) ON DELETE CASCADE,
    CONSTRAINT FK_RBA_Batch      FOREIGN KEY (PointBatchId) REFERENCES PointBatches (PointBatchId) ON DELETE CASCADE,
    CONSTRAINT CK_RBA_Points CHECK (Points > 0)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- E5. Voucher / coupon codes stock for "VoucherCode" rewards (movie tickets, gift vouchers…).
CREATE TABLE IF NOT EXISTS RewardVoucherCodes (
    VoucherCodeId  BIGINT       NOT NULL AUTO_INCREMENT,
    RewardItemId   INT          NOT NULL,
    Code           VARCHAR(120) NOT NULL,
    Pin            VARCHAR(60)  NULL,
    Status         VARCHAR(20)  NOT NULL DEFAULT 'Available',  -- Available | Assigned | Used | Expired | Void
    RedemptionId   BIGINT       NULL,
    ExpiresAt      DATETIME     NULL,
    CreatedAt      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    AssignedAt     DATETIME     NULL,
    PRIMARY KEY (VoucherCodeId),
    UNIQUE KEY UX_RewardVoucherCodes_Item_Code (RewardItemId, Code),
    KEY IX_RewardVoucherCodes_Available (RewardItemId, Status),
    CONSTRAINT FK_RewardVoucherCodes_Item       FOREIGN KEY (RewardItemId) REFERENCES RewardItems (RewardItemId) ON DELETE CASCADE,
    CONSTRAINT FK_RewardVoucherCodes_Redemption FOREIGN KEY (RedemptionId) REFERENCES Redemptions (RedemptionId) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- F. MERCHANT DUES & SETTLEMENT (PDF p.5 — app-only settlement, no offline collection)
-- -------------------------------------------------------------------------------------

-- F1. Settlement payments made by merchants through the app (Razorpay, like plan payments).
CREATE TABLE IF NOT EXISTS MerchantSettlements (
    MerchantSettlementId  BIGINT        NOT NULL AUTO_INCREMENT,
    SettlementRef         VARCHAR(30)   NOT NULL,
    BusinessId            INT           NOT NULL,
    Amount                DECIMAL(12,2) NOT NULL,
    TransactionCount      INT           NOT NULL DEFAULT 0,
    PeriodFrom            DATETIME      NULL,
    PeriodTo              DATETIME      NULL,
    Status                VARCHAR(20)   NOT NULL DEFAULT 'Created',  -- Created | Paid | Failed | Cancelled
    PaymentGateway        VARCHAR(30)   NOT NULL DEFAULT 'Razorpay',
    GatewayOrderId        VARCHAR(100)  NULL,
    GatewayPaymentId      VARCHAR(100)  NULL,
    GatewaySignature      VARCHAR(255)  NULL,
    PaidAt                DATETIME      NULL,
    CreatedAt             DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt             DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (MerchantSettlementId),
    UNIQUE KEY UX_MerchantSettlements_Ref (SettlementRef),
    UNIQUE KEY UX_MerchantSettlements_Order (GatewayOrderId),
    KEY IX_MerchantSettlements_Business (BusinessId, CreatedAt),
    CONSTRAINT FK_MerchantSettlements_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId),
    CONSTRAINT CK_MerchantSettlements_Amount CHECK (Amount > 0)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- link claims → settlement (added after MerchantSettlements exists)
SET @fk := (SELECT COUNT(*) FROM information_schema.TABLE_CONSTRAINTS
            WHERE CONSTRAINT_SCHEMA = DATABASE() AND CONSTRAINT_NAME = 'FK_RewardTransactions_Settlement');
SET @sql := IF(@fk = 0,
    'ALTER TABLE RewardTransactions ADD CONSTRAINT FK_RewardTransactions_Settlement FOREIGN KEY (MerchantSettlementId) REFERENCES MerchantSettlements (MerchantSettlementId) ON DELETE SET NULL',
    'SELECT 1');
PREPARE s FROM @sql; EXECUTE s; DEALLOCATE PREPARE s;

-- F2. Merchant dues ledger — every change to what the merchant owes, with the balance after it.
CREATE TABLE IF NOT EXISTS MerchantLedger (
    MerchantLedgerId  BIGINT        NOT NULL AUTO_INCREMENT,
    BusinessId        INT           NOT NULL,
    EntryType         VARCHAR(20)   NOT NULL,   -- Liability | Correction | Rollback | Settlement | Adjustment
    Amount            DECIMAL(12,2) NOT NULL,   -- + increases dues, − reduces dues
    BalanceAfter      DECIMAL(12,2) NOT NULL,
    ReferenceType     VARCHAR(30)   NULL,       -- RewardTransaction | MerchantSettlement | Admin
    ReferenceId       BIGINT        NULL,
    Note              VARCHAR(255)  NULL,
    CreatedAt         DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (MerchantLedgerId),
    KEY IX_MerchantLedger_Business (BusinessId, CreatedAt),
    KEY IX_MerchantLedger_Reference (ReferenceType, ReferenceId),
    CONSTRAINT FK_MerchantLedger_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- F3. Active / inactive history (limit reached → inactive, settled → reactivated).
CREATE TABLE IF NOT EXISTS MerchantStatusHistory (
    MerchantStatusHistoryId BIGINT      NOT NULL AUTO_INCREMENT,
    BusinessId              INT         NOT NULL,
    OldStatus               VARCHAR(20) NULL,
    NewStatus               VARCHAR(20) NOT NULL,
    Reason                  VARCHAR(30) NOT NULL,   -- AmountLimit | DateLimit | Settled | Admin
    OutstandingAtChange     DECIMAL(12,2) NULL,
    ActorUserId             INT         NULL,       -- NULL = system
    CreatedAt               DATETIME    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (MerchantStatusHistoryId),
    KEY IX_MerchantStatusHistory_Business (BusinessId, CreatedAt),
    CONSTRAINT FK_MerchantStatusHistory_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- G. TRUST, AUDIT & SUPPORT (PDF p.8, p.9 "analytics and fraud monitoring", p.10)
-- -------------------------------------------------------------------------------------

-- G1. Fraud / duplicate-claim flags for admin review.
CREATE TABLE IF NOT EXISTS FraudFlags (
    FraudFlagId          BIGINT       NOT NULL AUTO_INCREMENT,
    RewardTransactionId  BIGINT       NULL,
    UserId               INT          NULL,
    BusinessId           INT          NULL,
    RuleCode             VARCHAR(40)  NOT NULL,   -- DuplicateClaim | Velocity | AmountOutlier | GeoMismatch | Manual
    Severity             VARCHAR(10)  NOT NULL DEFAULT 'Medium',  -- Low | Medium | High
    Details              VARCHAR(1000) NULL,
    Status               VARCHAR(20)  NOT NULL DEFAULT 'Open',    -- Open | Dismissed | Confirmed
    ReviewedBy           INT          NULL,
    ReviewedAt           DATETIME     NULL,
    CreatedAt            DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (FraudFlagId),
    KEY IX_FraudFlags_Status (Status, CreatedAt),
    KEY IX_FraudFlags_Txn (RewardTransactionId),
    CONSTRAINT FK_FraudFlags_Txn      FOREIGN KEY (RewardTransactionId) REFERENCES RewardTransactions (RewardTransactionId) ON DELETE SET NULL,
    CONSTRAINT FK_FraudFlags_User     FOREIGN KEY (UserId)     REFERENCES Users (UserId) ON DELETE SET NULL,
    CONSTRAINT FK_FraudFlags_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- G2. Generic admin/system audit log (rule changes, limit changes, manual adjustments…).
CREATE TABLE IF NOT EXISTS AuditLogs (
    AuditLogId   BIGINT       NOT NULL AUTO_INCREMENT,
    ActorUserId  INT          NULL,
    ActorRole    VARCHAR(20)  NULL,       -- Admin | Business | User | System
    Action       VARCHAR(60)  NOT NULL,   -- e.g. RewardRule.Update, Merchant.LimitChange, Wallet.Adjust
    EntityType   VARCHAR(40)  NOT NULL,
    EntityId     VARCHAR(40)  NULL,
    OldValues    JSON         NULL,
    NewValues    JSON         NULL,
    IpAddress    VARCHAR(45)  NULL,
    CreatedAt    DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (AuditLogId),
    KEY IX_AuditLogs_Entity (EntityType, EntityId, CreatedAt),
    KEY IX_AuditLogs_Actor (ActorUserId, CreatedAt)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- G3. Support tickets + messages (PDF p.8 "customer notification / support", p.9 "notifications and support").
--     FAQ and chatbot are ON HOLD (owner decision, Dec 2026) — not created here.
CREATE TABLE IF NOT EXISTS SupportTickets (
    SupportTicketId      BIGINT       NOT NULL AUTO_INCREMENT,
    TicketRef            VARCHAR(30)  NOT NULL,
    UserId               INT          NOT NULL,          -- who raised it (customer or merchant owner)
    BusinessId           INT          NULL,
    RewardTransactionId  BIGINT       NULL,
    RedemptionId         BIGINT       NULL,
    Category             VARCHAR(40)  NOT NULL DEFAULT 'General',  -- Points | Rollback | Redemption | Settlement | Account | General
    Subject              VARCHAR(200) NOT NULL,
    Status               VARCHAR(20)  NOT NULL DEFAULT 'Open',     -- Open | InProgress | Resolved | Closed
    Priority             VARCHAR(10)  NOT NULL DEFAULT 'Normal',   -- Low | Normal | High
    AssignedToUserId     INT          NULL,
    CreatedAt            DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt            DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    ClosedAt             DATETIME     NULL,
    PRIMARY KEY (SupportTicketId),
    UNIQUE KEY UX_SupportTickets_Ref (TicketRef),
    KEY IX_SupportTickets_Status (Status, CreatedAt),
    KEY IX_SupportTickets_User (UserId),
    CONSTRAINT FK_SupportTickets_User       FOREIGN KEY (UserId) REFERENCES Users (UserId) ON DELETE CASCADE,
    CONSTRAINT FK_SupportTickets_Business   FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE SET NULL,
    CONSTRAINT FK_SupportTickets_Txn        FOREIGN KEY (RewardTransactionId) REFERENCES RewardTransactions (RewardTransactionId) ON DELETE SET NULL,
    CONSTRAINT FK_SupportTickets_Redemption FOREIGN KEY (RedemptionId) REFERENCES Redemptions (RedemptionId) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS SupportTicketMessages (
    SupportTicketMessageId BIGINT       NOT NULL AUTO_INCREMENT,
    SupportTicketId        BIGINT       NOT NULL,
    SenderUserId           INT          NULL,      -- NULL = system
    SenderType             VARCHAR(20)  NOT NULL,  -- Customer | Merchant | Admin | System
    Message                TEXT         NOT NULL,
    AttachmentUrl          VARCHAR(500) NULL,
    CreatedAt              DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (SupportTicketMessageId),
    KEY IX_SupportTicketMessages_Ticket (SupportTicketId, CreatedAt),
    CONSTRAINT FK_SupportTicketMessages_Ticket FOREIGN KEY (SupportTicketId) REFERENCES SupportTickets (SupportTicketId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- G4. Push-notification device tokens (expiry reminders, approvals) — in-app alerts keep using Notifications.
CREATE TABLE IF NOT EXISTS UserDevices (
    UserDeviceId  BIGINT       NOT NULL AUTO_INCREMENT,
    UserId        INT          NOT NULL,
    Platform      VARCHAR(10)  NOT NULL,      -- android | ios | web
    PushToken     VARCHAR(255) NOT NULL,
    LastSeenAt    DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CreatedAt     DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (UserDeviceId),
    UNIQUE KEY UX_UserDevices_Token (PushToken),
    KEY IX_UserDevices_User (UserId),
    CONSTRAINT FK_UserDevices_User FOREIGN KEY (UserId) REFERENCES Users (UserId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- =====================================================================================
-- Done. Check:  SHOW TABLES;   (23 new tables, see the list in the header of the rollback file)
-- =====================================================================================

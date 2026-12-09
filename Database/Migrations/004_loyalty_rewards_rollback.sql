-- =====================================================================================
-- Rollback for 004_loyalty_rewards.sql — drops ONLY the 23 loyalty tables it created.
-- WARNING: deletes all loyalty data (claims, wallets, points, redemptions, settlements).
-- Existing tables (Users, Businesses, Categories, Notifications, …) are not touched.
-- =====================================================================================
SET FOREIGN_KEY_CHECKS = 0;
DROP TABLE IF EXISTS
    UserDevices, SupportTicketMessages, SupportTickets, AuditLogs, FraudFlags,
    MerchantStatusHistory, MerchantLedger, RedemptionBatchAllocations, RewardVoucherCodes, Redemptions,
    RewardItems, RewardCategories, ScratchCards, PointLedger, PointBatches, Wallets,
    RewardTransactionActions, MerchantSettlements, RewardTransactions, MerchantQrCodes,
    MerchantLoyaltyAccounts, RewardRules, LoyaltySettings;
SET FOREIGN_KEY_CHECKS = 1;

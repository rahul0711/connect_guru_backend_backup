-- =====================================================================================
-- Connect Guru — 005: starter rewards for the marketplace (data only, no table changes)
-- Run AFTER 004_loyalty_rewards.sql. Safe to run more than once (each reward is added only if
-- a reward with the same title doesn't exist yet).
--
-- Point costs use the current setting 1 point = ₹0.10 (so ₹100 of value = 1,000 points).
-- At the default 20 points per ₹100 spent, a customer earns 1,000 points after ~₹5,000 of shopping.
--
-- Two kinds of rewards:
--   A. Connect Guru rewards  — merchandise / digital / gift vouchers, fulfilled by Connect Guru
--   B. Vendor rewards        — "₹100 off your next bill at <shop>", one per ENROLLED vendor,
--                               redeemed at that shop (FulfilmentType = PartnerRedeem)
--
-- Gift-voucher rewards (Amazon / Swiggy / movie) are created HIDDEN: they go live only after you
-- add real voucher codes in Admin → Rewards marketplace → “+ Codes” and press “Go live”.
-- Change titles, points, stock or images any time in Admin → Rewards marketplace.
-- =====================================================================================
SET NAMES utf8mb4;

-- helper: insert one reward if the title is new
-- (written as INSERT … SELECT … WHERE NOT EXISTS so it is idempotent)

-- ── A. Connect Guru rewards ──────────────────────────────────────────────────────────

-- Products & Merchandise (we ship them — customer enters a delivery address)
INSERT INTO RewardItems (RewardCategoryId, Title, Description, PointsCost, MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, 'Connect Guru T-shirt',
       'Soft cotton Connect Guru tee in saffron. Sizes M / L / XL — tell us your size in the address line.',
       2500, 299.00, 'Physical', 50, 1, 'Delivered in 7–10 working days. One per customer.', 1, 1
FROM RewardCategories c WHERE c.Name = 'Products & Merchandise'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE Title = 'Connect Guru T-shirt');

INSERT INTO RewardItems (RewardCategoryId, Title, Description, PointsCost, MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, 'Connect Guru coffee mug',
       'Ceramic 330 ml mug with the Connect Guru mascot.',
       1500, 199.00, 'Physical', 100, 2, 'Delivered in 7–10 working days.', 2, 1
FROM RewardCategories c WHERE c.Name = 'Products & Merchandise'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE Title = 'Connect Guru coffee mug');

-- Gift Vouchers (digital — our team sends it to the customer's phone)
INSERT INTO RewardItems (RewardCategoryId, Title, Description, PointsCost, MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, '₹50 mobile recharge',
       'Prepaid recharge worth ₹50 on the mobile number registered with Connect Guru.',
       500, 50.00, 'Digital', NULL, 4, 'Recharged within 48 hours on your registered number. Prepaid numbers only.', 1, 1
FROM RewardCategories c WHERE c.Name = 'Gift Vouchers'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE Title = '₹50 mobile recharge');

-- Gift Vouchers with instant codes — HIDDEN until real codes are added
INSERT INTO RewardItems (RewardCategoryId, Title, Description, PointsCost, MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, 'Amazon Pay gift card ₹100',
       'Instant Amazon Pay gift card code — add it to your Amazon Pay balance.',
       1000, 100.00, 'VoucherCode', NULL, 2, 'Code shown instantly after redeeming. Valid 12 months from issue.', 2, 0
FROM RewardCategories c WHERE c.Name = 'Gift Vouchers'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE Title = 'Amazon Pay gift card ₹100');

INSERT INTO RewardItems (RewardCategoryId, Title, Description, PointsCost, MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, 'Swiggy voucher ₹150',
       'Instant Swiggy money voucher for food delivery.',
       1500, 150.00, 'VoucherCode', NULL, 2, 'Code shown instantly after redeeming. Subject to Swiggy terms.', 1, 0
FROM RewardCategories c WHERE c.Name = 'Food & Dining'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE Title = 'Swiggy voucher ₹150');

INSERT INTO RewardItems (RewardCategoryId, Title, Description, PointsCost, MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, 'Movie ticket voucher ₹250',
       'Book any 2D movie at PVR / INOX with this code (up to ₹250).',
       2500, 250.00, 'VoucherCode', NULL, 2, 'Code shown instantly after redeeming. Not valid on recliner seats or convenience fees.', 1, 0
FROM RewardCategories c WHERE c.Name = 'Movie Tickets'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE Title = 'Movie ticket voucher ₹250');

-- Lifestyle & Experiences (digital passes sent by our team)
INSERT INTO RewardItems (RewardCategoryId, Title, Description, PointsCost, MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, '1-week gym trial pass',
       'Seven days of free access at a partner gym near you.',
       3000, 500.00, 'Digital', 20, 1, 'Pass details are sent within 48 hours. Subject to the gym''s rules.', 1, 1
FROM RewardCategories c WHERE c.Name = 'Lifestyle Services'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE Title = '1-week gym trial pass');

INSERT INTO RewardItems (RewardCategoryId, Title, Description, PointsCost, MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, 'Weekend experience voucher ₹500',
       'Use towards a weekend trek, workshop or adventure activity booked through Connect Guru.',
       5000, 500.00, 'Digital', 10, 1, 'Our team contacts you within 48 hours to book. Valid 6 months.', 1, 1
FROM RewardCategories c WHERE c.Name = 'Experiences'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE Title = 'Weekend experience voucher ₹500');

-- ── B. Vendor rewards — one per ENROLLED vendor (redeemed at that shop) ───────────────
-- Re-run this script after enrolling more vendors to give them a reward too.
INSERT INTO RewardItems (RewardCategoryId, PartnerBusinessId, Title, Description, PointsCost, MrpAmount, FulfilmentType, StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, b.BusinessId,
       CONCAT('₹100 off your next bill at ', b.BusinessName),
       CONCAT('Show this reward at ', b.BusinessName, ', ', b.City, ' and get ₹100 off a bill of ₹500 or more.'),
       1000, 100.00, 'PartnerRedeem', NULL, 2,
       'Minimum bill ₹500. Show the redemption reference at the counter. Valid 3 months from redeeming.',
       10, 1
FROM MerchantLoyaltyAccounts a
INNER JOIN Businesses b ON b.BusinessId = a.BusinessId
INNER JOIN RewardCategories c ON c.Name = 'Food & Dining'
WHERE a.IsEnrolled = 1 AND b.Status = 'Approved'
  AND NOT EXISTS (SELECT 1 FROM RewardItems r WHERE r.PartnerBusinessId = b.BusinessId AND r.FulfilmentType = 'PartnerRedeem');

-- ── check ───────────────────────────────────────────────────────────────────────────
SELECT c.Name AS Category, r.Title, r.PointsCost, r.FulfilmentType,
       IF(r.IsActive = 1, 'LIVE', 'hidden — add codes') AS State,
       COALESCE(b.BusinessName, 'Connect Guru') AS Provider
FROM RewardItems r
INNER JOIN RewardCategories c ON c.RewardCategoryId = r.RewardCategoryId
LEFT JOIN Businesses b ON b.BusinessId = r.PartnerBusinessId
ORDER BY c.DisplayOrder, r.DisplayOrder, r.PointsCost;

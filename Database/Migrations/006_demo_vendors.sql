-- =====================================================================================
-- Connect Guru — 006: demo vendors (bakeries & stores, Pune)
-- DATA ONLY: inserts rows into EXISTING tables. No CREATE TABLE, no ALTER, no temporary tables.
-- Run AFTER 004_loyalty_rewards.sql (and 005 if you want the starter rewards).
-- Safe to run more than once: anything that already exists is skipped.
--
-- Existing tables it writes rows into, for EACH vendor:
--   Users                    owner login — password stored as plain text: Test12345
--   UserRoles                role "Business"
--   Businesses               Status = Approved, address, map location, timings, description
--   BusinessCategories       "Bakeries & Cafes" or "Sweets & Snacks"
--   BusinessServices         3 popular items with prices
--   BusinessSubscriptions    the Free plan (only if an active plan with Price = 0 exists)
--   MerchantLoyaltyAccounts  enrolled in rewards (default limit / cycle from LoyaltySettings)
--   MerchantQrCodes          "Main counter" QR
--   RewardItems              "₹100 off your next bill at <shop>" (1,000 pts)
-- Plus 2 rows in the existing Categories table (only if those names don't exist yet).
--
-- Shop names / areas are real, well-known Pune places. Phone numbers (90000001xx) and emails
-- (@connectguru.test) are PLACEHOLDERS so no SMS / OTP / call reaches the real shop.
-- Prices are approximate. Replace or remove these before showing the app to the public.
-- =====================================================================================
SET NAMES utf8mb4;

-- ── categories (rows in the existing Categories table) ──────────────────────────────
INSERT INTO Categories (CategoryName, Description, IsActive, CreatedAt, UpdatedAt)
SELECT 'Bakeries & Cafes', 'Bakeries, cake shops, patisseries and cafes', 1, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Categories WHERE CategoryName = 'Bakeries & Cafes');

INSERT INTO Categories (CategoryName, Description, IsActive, CreatedAt, UpdatedAt)
SELECT 'Sweets & Snacks', 'Sweet shops, namkeen, wafers and dessert stores', 1, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Categories WHERE CategoryName = 'Sweets & Snacks');

-- the "Business" role (the app creates it the same way if missing)
INSERT INTO Roles (RoleName)
SELECT 'Business' WHERE NOT EXISTS (SELECT 1 FROM Roles WHERE RoleName = 'Business');
SET @role = (SELECT RoleId FROM Roles WHERE RoleName = 'Business' ORDER BY RoleId LIMIT 1);

-- ═════ 1. Kayani Bakery ═════
SET @email = 'kayani.bakery@connectguru.test', @owner = 'Kayani Bakery Owner', @phone = '9000000101', @name = 'Kayani Bakery',
    @addr = '6, Arjun Marg, East Street, Camp', @pin = '411001', @lat = 18.5160000, @lng = 73.8789000,
    @desc = 'Iconic Pune bakery since 1955, famous for Shrewsbury biscuits, mawa cakes and fresh breads.', @open = '07:30:00', @close = '20:30:00', @cat = 'Bakeries & Cafes';

INSERT INTO Users (FullName, Email, PhoneNumber, PasswordHash, Address, City, State, Country, Pincode, Status, CreatedAt, UpdatedAt)
SELECT @owner, @email, @phone, 'Test12345', @addr, 'Pune', 'Maharashtra', 'India', @pin, 'Active', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Users WHERE Email = @email);
SET @uid = (SELECT UserId FROM Users WHERE Email = @email ORDER BY UserId LIMIT 1);

INSERT INTO UserRoles (UserId, RoleId, CreatedAt)
SELECT @uid, @role, NOW()
WHERE NOT EXISTS (SELECT 1 FROM UserRoles WHERE UserId = @uid);

INSERT INTO Businesses (OwnerUserId, BusinessName, Email, PhoneNumber, Address, City, State, Country, Pincode,
                        Latitude, Longitude, Description, WhatsAppNumber, OpeningTime, ClosingTime, WorkingDays,
                        Status, ApprovedAt, CreatedAt, UpdatedAt)
SELECT @uid, @name, @email, @phone, @addr, 'Pune', 'Maharashtra', 'India', @pin,
       @lat, @lng, @desc, @phone, @open, @close, 'Mon,Tue,Wed,Thu,Fri,Sat,Sun',
       'Approved', NOW(), NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Businesses WHERE OwnerUserId = @uid);
SET @bid = (SELECT BusinessId FROM Businesses WHERE OwnerUserId = @uid ORDER BY BusinessId LIMIT 1);

INSERT INTO BusinessCategories (BusinessId, CategoryId, CreatedAt)
SELECT @bid, c.CategoryId, NOW() FROM Categories c
WHERE c.CategoryName = @cat
  AND NOT EXISTS (SELECT 1 FROM BusinessCategories x WHERE x.BusinessId = @bid AND x.CategoryId = c.CategoryId)
ORDER BY c.CategoryId LIMIT 1;

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Shrewsbury biscuits (400 g)', 'The signature buttery biscuit', 300.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Shrewsbury biscuits (400 g)');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Mawa cake (pack of 6)', 'Soft cardamom mawa cakes', 180.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Mawa cake (pack of 6)');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Wheat bread loaf', 'Baked fresh every morning', 60.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Wheat bread loaf');

INSERT INTO BusinessSubscriptions (BusinessId, PlanId, StartDate, EndDate, Status, CreatedAt, UpdatedAt)
SELECT @bid, p.PlanId, UTC_TIMESTAMP(), DATE_ADD(UTC_TIMESTAMP(), INTERVAL p.DurationInDays DAY), 'Active', NOW(), NOW()
FROM Plans p
WHERE p.IsActive = 1 AND p.Price = 0
  AND NOT EXISTS (SELECT 1 FROM BusinessSubscriptions x WHERE x.BusinessId = @bid)
ORDER BY p.PlanId LIMIT 1;

INSERT INTO MerchantLoyaltyAccounts (BusinessId, IsEnrolled, AmountLimit, SettlementCycleDays)
SELECT @bid, 1,
       COALESCE((SELECT CAST(SettingValue AS DECIMAL(12,2)) FROM LoyaltySettings WHERE SettingKey = 'DefaultMerchantAmountLimit'), 2000),
       COALESCE((SELECT CAST(SettingValue AS UNSIGNED)      FROM LoyaltySettings WHERE SettingKey = 'DefaultSettlementCycleDays'), 7)
WHERE NOT EXISTS (SELECT 1 FROM MerchantLoyaltyAccounts WHERE BusinessId = @bid);

INSERT INTO MerchantQrCodes (BusinessId, QrToken, Label)
SELECT @bid, REPLACE(REPLACE(REPLACE(TO_BASE64(RANDOM_BYTES(18)), '+', '-'), '/', '_'), '=', ''), 'Main counter'
WHERE NOT EXISTS (SELECT 1 FROM MerchantQrCodes WHERE BusinessId = @bid AND IsActive = 1);

INSERT INTO RewardItems (RewardCategoryId, PartnerBusinessId, Title, Description, PointsCost, MrpAmount, FulfilmentType,
                         StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, @bid, CONCAT('₹100 off your next bill at ', @name),
       CONCAT('Show this reward at ', @name, ', Pune and get ₹100 off a bill of ₹500 or more.'),
       1000, 100.00, 'PartnerRedeem', NULL, 2,
       'Minimum bill ₹500. Show the redemption reference at the counter. Valid 3 months from redeeming.', 10, 1
FROM RewardCategories c
WHERE c.Name = 'Food & Dining'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE PartnerBusinessId = @bid AND FulfilmentType = 'PartnerRedeem')
ORDER BY c.RewardCategoryId LIMIT 1;

-- ═════ 2. German Bakery ═════
SET @email = 'german.bakery@connectguru.test', @owner = 'German Bakery Owner', @phone = '9000000102', @name = 'German Bakery',
    @addr = '292, North Main Road, Koregaon Park', @pin = '411001', @lat = 18.5365000, @lng = 73.8936000,
    @desc = 'Koregaon Park landmark café and bakery — cheesecakes, croissants, sandwiches and coffee.', @open = '07:30:00', @close = '23:00:00', @cat = 'Bakeries & Cafes';

INSERT INTO Users (FullName, Email, PhoneNumber, PasswordHash, Address, City, State, Country, Pincode, Status, CreatedAt, UpdatedAt)
SELECT @owner, @email, @phone, 'Test12345', @addr, 'Pune', 'Maharashtra', 'India', @pin, 'Active', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Users WHERE Email = @email);
SET @uid = (SELECT UserId FROM Users WHERE Email = @email ORDER BY UserId LIMIT 1);

INSERT INTO UserRoles (UserId, RoleId, CreatedAt)
SELECT @uid, @role, NOW()
WHERE NOT EXISTS (SELECT 1 FROM UserRoles WHERE UserId = @uid);

INSERT INTO Businesses (OwnerUserId, BusinessName, Email, PhoneNumber, Address, City, State, Country, Pincode,
                        Latitude, Longitude, Description, WhatsAppNumber, OpeningTime, ClosingTime, WorkingDays,
                        Status, ApprovedAt, CreatedAt, UpdatedAt)
SELECT @uid, @name, @email, @phone, @addr, 'Pune', 'Maharashtra', 'India', @pin,
       @lat, @lng, @desc, @phone, @open, @close, 'Mon,Tue,Wed,Thu,Fri,Sat,Sun',
       'Approved', NOW(), NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Businesses WHERE OwnerUserId = @uid);
SET @bid = (SELECT BusinessId FROM Businesses WHERE OwnerUserId = @uid ORDER BY BusinessId LIMIT 1);

INSERT INTO BusinessCategories (BusinessId, CategoryId, CreatedAt)
SELECT @bid, c.CategoryId, NOW() FROM Categories c
WHERE c.CategoryName = @cat
  AND NOT EXISTS (SELECT 1 FROM BusinessCategories x WHERE x.BusinessId = @bid AND x.CategoryId = c.CategoryId)
ORDER BY c.CategoryId LIMIT 1;

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Blueberry cheesecake', 'Per slice', 220.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Blueberry cheesecake');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Butter croissant', 'Flaky, baked in-house', 120.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Butter croissant');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Cappuccino', 'Regular', 150.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Cappuccino');

INSERT INTO BusinessSubscriptions (BusinessId, PlanId, StartDate, EndDate, Status, CreatedAt, UpdatedAt)
SELECT @bid, p.PlanId, UTC_TIMESTAMP(), DATE_ADD(UTC_TIMESTAMP(), INTERVAL p.DurationInDays DAY), 'Active', NOW(), NOW()
FROM Plans p
WHERE p.IsActive = 1 AND p.Price = 0
  AND NOT EXISTS (SELECT 1 FROM BusinessSubscriptions x WHERE x.BusinessId = @bid)
ORDER BY p.PlanId LIMIT 1;

INSERT INTO MerchantLoyaltyAccounts (BusinessId, IsEnrolled, AmountLimit, SettlementCycleDays)
SELECT @bid, 1,
       COALESCE((SELECT CAST(SettingValue AS DECIMAL(12,2)) FROM LoyaltySettings WHERE SettingKey = 'DefaultMerchantAmountLimit'), 2000),
       COALESCE((SELECT CAST(SettingValue AS UNSIGNED)      FROM LoyaltySettings WHERE SettingKey = 'DefaultSettlementCycleDays'), 7)
WHERE NOT EXISTS (SELECT 1 FROM MerchantLoyaltyAccounts WHERE BusinessId = @bid);

INSERT INTO MerchantQrCodes (BusinessId, QrToken, Label)
SELECT @bid, REPLACE(REPLACE(REPLACE(TO_BASE64(RANDOM_BYTES(18)), '+', '-'), '/', '_'), '=', ''), 'Main counter'
WHERE NOT EXISTS (SELECT 1 FROM MerchantQrCodes WHERE BusinessId = @bid AND IsActive = 1);

INSERT INTO RewardItems (RewardCategoryId, PartnerBusinessId, Title, Description, PointsCost, MrpAmount, FulfilmentType,
                         StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, @bid, CONCAT('₹100 off your next bill at ', @name),
       CONCAT('Show this reward at ', @name, ', Pune and get ₹100 off a bill of ₹500 or more.'),
       1000, 100.00, 'PartnerRedeem', NULL, 2,
       'Minimum bill ₹500. Show the redemption reference at the counter. Valid 3 months from redeeming.', 10, 1
FROM RewardCategories c
WHERE c.Name = 'Food & Dining'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE PartnerBusinessId = @bid AND FulfilmentType = 'PartnerRedeem')
ORDER BY c.RewardCategoryId LIMIT 1;

-- ═════ 3. Marz-o-rin ═════
SET @email = 'marzorin@connectguru.test', @owner = 'Marz-o-rin Owner', @phone = '9000000103', @name = 'Marz-o-rin',
    @addr = '6, Moledina Road, MG Road, Camp', @pin = '411001', @lat = 18.5168000, @lng = 73.8768000,
    @desc = 'Much-loved Camp café since 1965 — chicken sandwiches, cold coffee, pastries and pies.', @open = '09:00:00', @close = '22:30:00', @cat = 'Bakeries & Cafes';

INSERT INTO Users (FullName, Email, PhoneNumber, PasswordHash, Address, City, State, Country, Pincode, Status, CreatedAt, UpdatedAt)
SELECT @owner, @email, @phone, 'Test12345', @addr, 'Pune', 'Maharashtra', 'India', @pin, 'Active', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Users WHERE Email = @email);
SET @uid = (SELECT UserId FROM Users WHERE Email = @email ORDER BY UserId LIMIT 1);

INSERT INTO UserRoles (UserId, RoleId, CreatedAt)
SELECT @uid, @role, NOW()
WHERE NOT EXISTS (SELECT 1 FROM UserRoles WHERE UserId = @uid);

INSERT INTO Businesses (OwnerUserId, BusinessName, Email, PhoneNumber, Address, City, State, Country, Pincode,
                        Latitude, Longitude, Description, WhatsAppNumber, OpeningTime, ClosingTime, WorkingDays,
                        Status, ApprovedAt, CreatedAt, UpdatedAt)
SELECT @uid, @name, @email, @phone, @addr, 'Pune', 'Maharashtra', 'India', @pin,
       @lat, @lng, @desc, @phone, @open, @close, 'Mon,Tue,Wed,Thu,Fri,Sat,Sun',
       'Approved', NOW(), NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Businesses WHERE OwnerUserId = @uid);
SET @bid = (SELECT BusinessId FROM Businesses WHERE OwnerUserId = @uid ORDER BY BusinessId LIMIT 1);

INSERT INTO BusinessCategories (BusinessId, CategoryId, CreatedAt)
SELECT @bid, c.CategoryId, NOW() FROM Categories c
WHERE c.CategoryName = @cat
  AND NOT EXISTS (SELECT 1 FROM BusinessCategories x WHERE x.BusinessId = @bid AND x.CategoryId = c.CategoryId)
ORDER BY c.CategoryId LIMIT 1;

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Chicken sandwich', 'The Marz-o-rin classic', 110.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Chicken sandwich');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Cold coffee', 'Thick and creamy', 120.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Cold coffee');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Chocolate pastry', 'Per piece', 90.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Chocolate pastry');

INSERT INTO BusinessSubscriptions (BusinessId, PlanId, StartDate, EndDate, Status, CreatedAt, UpdatedAt)
SELECT @bid, p.PlanId, UTC_TIMESTAMP(), DATE_ADD(UTC_TIMESTAMP(), INTERVAL p.DurationInDays DAY), 'Active', NOW(), NOW()
FROM Plans p
WHERE p.IsActive = 1 AND p.Price = 0
  AND NOT EXISTS (SELECT 1 FROM BusinessSubscriptions x WHERE x.BusinessId = @bid)
ORDER BY p.PlanId LIMIT 1;

INSERT INTO MerchantLoyaltyAccounts (BusinessId, IsEnrolled, AmountLimit, SettlementCycleDays)
SELECT @bid, 1,
       COALESCE((SELECT CAST(SettingValue AS DECIMAL(12,2)) FROM LoyaltySettings WHERE SettingKey = 'DefaultMerchantAmountLimit'), 2000),
       COALESCE((SELECT CAST(SettingValue AS UNSIGNED)      FROM LoyaltySettings WHERE SettingKey = 'DefaultSettlementCycleDays'), 7)
WHERE NOT EXISTS (SELECT 1 FROM MerchantLoyaltyAccounts WHERE BusinessId = @bid);

INSERT INTO MerchantQrCodes (BusinessId, QrToken, Label)
SELECT @bid, REPLACE(REPLACE(REPLACE(TO_BASE64(RANDOM_BYTES(18)), '+', '-'), '/', '_'), '=', ''), 'Main counter'
WHERE NOT EXISTS (SELECT 1 FROM MerchantQrCodes WHERE BusinessId = @bid AND IsActive = 1);

INSERT INTO RewardItems (RewardCategoryId, PartnerBusinessId, Title, Description, PointsCost, MrpAmount, FulfilmentType,
                         StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, @bid, CONCAT('₹100 off your next bill at ', @name),
       CONCAT('Show this reward at ', @name, ', Pune and get ₹100 off a bill of ₹500 or more.'),
       1000, 100.00, 'PartnerRedeem', NULL, 2,
       'Minimum bill ₹500. Show the redemption reference at the counter. Valid 3 months from redeeming.', 10, 1
FROM RewardCategories c
WHERE c.Name = 'Food & Dining'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE PartnerBusinessId = @bid AND FulfilmentType = 'PartnerRedeem')
ORDER BY c.RewardCategoryId LIMIT 1;

-- ═════ 4. Chitale Bandhu Mithaiwale ═════
SET @email = 'chitale.bandhu@connectguru.test', @owner = 'Chitale Bandhu Owner', @phone = '9000000104', @name = 'Chitale Bandhu Mithaiwale',
    @addr = 'Bajirao Road, Sadashiv Peth', @pin = '411030', @lat = 18.5135000, @lng = 73.8530000,
    @desc = 'Legendary Pune sweet shop — Bakarwadi, Amba Barfi, Shrikhand and traditional Maharashtrian sweets.', @open = '08:00:00', @close = '21:00:00', @cat = 'Sweets & Snacks';

INSERT INTO Users (FullName, Email, PhoneNumber, PasswordHash, Address, City, State, Country, Pincode, Status, CreatedAt, UpdatedAt)
SELECT @owner, @email, @phone, 'Test12345', @addr, 'Pune', 'Maharashtra', 'India', @pin, 'Active', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Users WHERE Email = @email);
SET @uid = (SELECT UserId FROM Users WHERE Email = @email ORDER BY UserId LIMIT 1);

INSERT INTO UserRoles (UserId, RoleId, CreatedAt)
SELECT @uid, @role, NOW()
WHERE NOT EXISTS (SELECT 1 FROM UserRoles WHERE UserId = @uid);

INSERT INTO Businesses (OwnerUserId, BusinessName, Email, PhoneNumber, Address, City, State, Country, Pincode,
                        Latitude, Longitude, Description, WhatsAppNumber, OpeningTime, ClosingTime, WorkingDays,
                        Status, ApprovedAt, CreatedAt, UpdatedAt)
SELECT @uid, @name, @email, @phone, @addr, 'Pune', 'Maharashtra', 'India', @pin,
       @lat, @lng, @desc, @phone, @open, @close, 'Mon,Tue,Wed,Thu,Fri,Sat,Sun',
       'Approved', NOW(), NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Businesses WHERE OwnerUserId = @uid);
SET @bid = (SELECT BusinessId FROM Businesses WHERE OwnerUserId = @uid ORDER BY BusinessId LIMIT 1);

INSERT INTO BusinessCategories (BusinessId, CategoryId, CreatedAt)
SELECT @bid, c.CategoryId, NOW() FROM Categories c
WHERE c.CategoryName = @cat
  AND NOT EXISTS (SELECT 1 FROM BusinessCategories x WHERE x.BusinessId = @bid AND x.CategoryId = c.CategoryId)
ORDER BY c.CategoryId LIMIT 1;

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Bakarwadi (250 g)', 'Crispy spiced rolls', 110.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Bakarwadi (250 g)');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Amba Barfi (250 g)', 'Mango barfi', 250.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Amba Barfi (250 g)');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Kesar Shrikhand (500 g)', 'Saffron shrikhand', 220.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Kesar Shrikhand (500 g)');

INSERT INTO BusinessSubscriptions (BusinessId, PlanId, StartDate, EndDate, Status, CreatedAt, UpdatedAt)
SELECT @bid, p.PlanId, UTC_TIMESTAMP(), DATE_ADD(UTC_TIMESTAMP(), INTERVAL p.DurationInDays DAY), 'Active', NOW(), NOW()
FROM Plans p
WHERE p.IsActive = 1 AND p.Price = 0
  AND NOT EXISTS (SELECT 1 FROM BusinessSubscriptions x WHERE x.BusinessId = @bid)
ORDER BY p.PlanId LIMIT 1;

INSERT INTO MerchantLoyaltyAccounts (BusinessId, IsEnrolled, AmountLimit, SettlementCycleDays)
SELECT @bid, 1,
       COALESCE((SELECT CAST(SettingValue AS DECIMAL(12,2)) FROM LoyaltySettings WHERE SettingKey = 'DefaultMerchantAmountLimit'), 2000),
       COALESCE((SELECT CAST(SettingValue AS UNSIGNED)      FROM LoyaltySettings WHERE SettingKey = 'DefaultSettlementCycleDays'), 7)
WHERE NOT EXISTS (SELECT 1 FROM MerchantLoyaltyAccounts WHERE BusinessId = @bid);

INSERT INTO MerchantQrCodes (BusinessId, QrToken, Label)
SELECT @bid, REPLACE(REPLACE(REPLACE(TO_BASE64(RANDOM_BYTES(18)), '+', '-'), '/', '_'), '=', ''), 'Main counter'
WHERE NOT EXISTS (SELECT 1 FROM MerchantQrCodes WHERE BusinessId = @bid AND IsActive = 1);

INSERT INTO RewardItems (RewardCategoryId, PartnerBusinessId, Title, Description, PointsCost, MrpAmount, FulfilmentType,
                         StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, @bid, CONCAT('₹100 off your next bill at ', @name),
       CONCAT('Show this reward at ', @name, ', Pune and get ₹100 off a bill of ₹500 or more.'),
       1000, 100.00, 'PartnerRedeem', NULL, 2,
       'Minimum bill ₹500. Show the redemption reference at the counter. Valid 3 months from redeeming.', 10, 1
FROM RewardCategories c
WHERE c.Name = 'Food & Dining'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE PartnerBusinessId = @bid AND FulfilmentType = 'PartnerRedeem')
ORDER BY c.RewardCategoryId LIMIT 1;

-- ═════ 5. Budhani Wafers ═════
SET @email = 'budhani.wafers@connectguru.test', @owner = 'Budhani Wafers Owner', @phone = '9000000105', @name = 'Budhani Wafers',
    @addr = 'MG Road, Camp', @pin = '411001', @lat = 18.5150000, @lng = 73.8780000,
    @desc = 'Freshly fried potato wafers and chivda, a Camp favourite for generations.', @open = '10:00:00', @close = '21:30:00', @cat = 'Sweets & Snacks';

INSERT INTO Users (FullName, Email, PhoneNumber, PasswordHash, Address, City, State, Country, Pincode, Status, CreatedAt, UpdatedAt)
SELECT @owner, @email, @phone, 'Test12345', @addr, 'Pune', 'Maharashtra', 'India', @pin, 'Active', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Users WHERE Email = @email);
SET @uid = (SELECT UserId FROM Users WHERE Email = @email ORDER BY UserId LIMIT 1);

INSERT INTO UserRoles (UserId, RoleId, CreatedAt)
SELECT @uid, @role, NOW()
WHERE NOT EXISTS (SELECT 1 FROM UserRoles WHERE UserId = @uid);

INSERT INTO Businesses (OwnerUserId, BusinessName, Email, PhoneNumber, Address, City, State, Country, Pincode,
                        Latitude, Longitude, Description, WhatsAppNumber, OpeningTime, ClosingTime, WorkingDays,
                        Status, ApprovedAt, CreatedAt, UpdatedAt)
SELECT @uid, @name, @email, @phone, @addr, 'Pune', 'Maharashtra', 'India', @pin,
       @lat, @lng, @desc, @phone, @open, @close, 'Mon,Tue,Wed,Thu,Fri,Sat,Sun',
       'Approved', NOW(), NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Businesses WHERE OwnerUserId = @uid);
SET @bid = (SELECT BusinessId FROM Businesses WHERE OwnerUserId = @uid ORDER BY BusinessId LIMIT 1);

INSERT INTO BusinessCategories (BusinessId, CategoryId, CreatedAt)
SELECT @bid, c.CategoryId, NOW() FROM Categories c
WHERE c.CategoryName = @cat
  AND NOT EXISTS (SELECT 1 FROM BusinessCategories x WHERE x.BusinessId = @bid AND x.CategoryId = c.CategoryId)
ORDER BY c.CategoryId LIMIT 1;

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Salted potato wafers (250 g)', 'Fried fresh daily', 120.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Salted potato wafers (250 g)');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Masala wafers (250 g)', 'Spicy masala coating', 130.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Masala wafers (250 g)');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Chivda (250 g)', 'Pune-style poha chivda', 100.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Chivda (250 g)');

INSERT INTO BusinessSubscriptions (BusinessId, PlanId, StartDate, EndDate, Status, CreatedAt, UpdatedAt)
SELECT @bid, p.PlanId, UTC_TIMESTAMP(), DATE_ADD(UTC_TIMESTAMP(), INTERVAL p.DurationInDays DAY), 'Active', NOW(), NOW()
FROM Plans p
WHERE p.IsActive = 1 AND p.Price = 0
  AND NOT EXISTS (SELECT 1 FROM BusinessSubscriptions x WHERE x.BusinessId = @bid)
ORDER BY p.PlanId LIMIT 1;

INSERT INTO MerchantLoyaltyAccounts (BusinessId, IsEnrolled, AmountLimit, SettlementCycleDays)
SELECT @bid, 1,
       COALESCE((SELECT CAST(SettingValue AS DECIMAL(12,2)) FROM LoyaltySettings WHERE SettingKey = 'DefaultMerchantAmountLimit'), 2000),
       COALESCE((SELECT CAST(SettingValue AS UNSIGNED)      FROM LoyaltySettings WHERE SettingKey = 'DefaultSettlementCycleDays'), 7)
WHERE NOT EXISTS (SELECT 1 FROM MerchantLoyaltyAccounts WHERE BusinessId = @bid);

INSERT INTO MerchantQrCodes (BusinessId, QrToken, Label)
SELECT @bid, REPLACE(REPLACE(REPLACE(TO_BASE64(RANDOM_BYTES(18)), '+', '-'), '/', '_'), '=', ''), 'Main counter'
WHERE NOT EXISTS (SELECT 1 FROM MerchantQrCodes WHERE BusinessId = @bid AND IsActive = 1);

INSERT INTO RewardItems (RewardCategoryId, PartnerBusinessId, Title, Description, PointsCost, MrpAmount, FulfilmentType,
                         StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, @bid, CONCAT('₹100 off your next bill at ', @name),
       CONCAT('Show this reward at ', @name, ', Pune and get ₹100 off a bill of ₹500 or more.'),
       1000, 100.00, 'PartnerRedeem', NULL, 2,
       'Minimum bill ₹500. Show the redemption reference at the counter. Valid 3 months from redeeming.', 10, 1
FROM RewardCategories c
WHERE c.Name = 'Food & Dining'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE PartnerBusinessId = @bid AND FulfilmentType = 'PartnerRedeem')
ORDER BY c.RewardCategoryId LIMIT 1;

-- ═════ 6. Sujata Mastani ═════
SET @email = 'sujata.mastani@connectguru.test', @owner = 'Sujata Mastani Owner', @phone = '9000000106', @name = 'Sujata Mastani',
    @addr = 'Bajirao Road, Sadashiv Peth', @pin = '411030', @lat = 18.5100000, @lng = 73.8510000,
    @desc = 'Home of Pune''s famous Mastani — thick milkshakes topped with ice cream and dry fruits.', @open = '10:30:00', @close = '23:00:00', @cat = 'Sweets & Snacks';

INSERT INTO Users (FullName, Email, PhoneNumber, PasswordHash, Address, City, State, Country, Pincode, Status, CreatedAt, UpdatedAt)
SELECT @owner, @email, @phone, 'Test12345', @addr, 'Pune', 'Maharashtra', 'India', @pin, 'Active', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Users WHERE Email = @email);
SET @uid = (SELECT UserId FROM Users WHERE Email = @email ORDER BY UserId LIMIT 1);

INSERT INTO UserRoles (UserId, RoleId, CreatedAt)
SELECT @uid, @role, NOW()
WHERE NOT EXISTS (SELECT 1 FROM UserRoles WHERE UserId = @uid);

INSERT INTO Businesses (OwnerUserId, BusinessName, Email, PhoneNumber, Address, City, State, Country, Pincode,
                        Latitude, Longitude, Description, WhatsAppNumber, OpeningTime, ClosingTime, WorkingDays,
                        Status, ApprovedAt, CreatedAt, UpdatedAt)
SELECT @uid, @name, @email, @phone, @addr, 'Pune', 'Maharashtra', 'India', @pin,
       @lat, @lng, @desc, @phone, @open, @close, 'Mon,Tue,Wed,Thu,Fri,Sat,Sun',
       'Approved', NOW(), NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM Businesses WHERE OwnerUserId = @uid);
SET @bid = (SELECT BusinessId FROM Businesses WHERE OwnerUserId = @uid ORDER BY BusinessId LIMIT 1);

INSERT INTO BusinessCategories (BusinessId, CategoryId, CreatedAt)
SELECT @bid, c.CategoryId, NOW() FROM Categories c
WHERE c.CategoryName = @cat
  AND NOT EXISTS (SELECT 1 FROM BusinessCategories x WHERE x.BusinessId = @bid AND x.CategoryId = c.CategoryId)
ORDER BY c.CategoryId LIMIT 1;

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Mango Mastani', 'Signature mastani', 150.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Mango Mastani');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Sitafal Mastani', 'Seasonal custard-apple', 170.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Sitafal Mastani');

INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
SELECT @bid, 'Dry-fruit Mastani', 'Loaded with dry fruits', 180.00, TRUE, NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM BusinessServices WHERE BusinessId = @bid AND ServiceName = 'Dry-fruit Mastani');

INSERT INTO BusinessSubscriptions (BusinessId, PlanId, StartDate, EndDate, Status, CreatedAt, UpdatedAt)
SELECT @bid, p.PlanId, UTC_TIMESTAMP(), DATE_ADD(UTC_TIMESTAMP(), INTERVAL p.DurationInDays DAY), 'Active', NOW(), NOW()
FROM Plans p
WHERE p.IsActive = 1 AND p.Price = 0
  AND NOT EXISTS (SELECT 1 FROM BusinessSubscriptions x WHERE x.BusinessId = @bid)
ORDER BY p.PlanId LIMIT 1;

INSERT INTO MerchantLoyaltyAccounts (BusinessId, IsEnrolled, AmountLimit, SettlementCycleDays)
SELECT @bid, 1,
       COALESCE((SELECT CAST(SettingValue AS DECIMAL(12,2)) FROM LoyaltySettings WHERE SettingKey = 'DefaultMerchantAmountLimit'), 2000),
       COALESCE((SELECT CAST(SettingValue AS UNSIGNED)      FROM LoyaltySettings WHERE SettingKey = 'DefaultSettlementCycleDays'), 7)
WHERE NOT EXISTS (SELECT 1 FROM MerchantLoyaltyAccounts WHERE BusinessId = @bid);

INSERT INTO MerchantQrCodes (BusinessId, QrToken, Label)
SELECT @bid, REPLACE(REPLACE(REPLACE(TO_BASE64(RANDOM_BYTES(18)), '+', '-'), '/', '_'), '=', ''), 'Main counter'
WHERE NOT EXISTS (SELECT 1 FROM MerchantQrCodes WHERE BusinessId = @bid AND IsActive = 1);

INSERT INTO RewardItems (RewardCategoryId, PartnerBusinessId, Title, Description, PointsCost, MrpAmount, FulfilmentType,
                         StockQuantity, PerUserLimit, Terms, DisplayOrder, IsActive)
SELECT c.RewardCategoryId, @bid, CONCAT('₹100 off your next bill at ', @name),
       CONCAT('Show this reward at ', @name, ', Pune and get ₹100 off a bill of ₹500 or more.'),
       1000, 100.00, 'PartnerRedeem', NULL, 2,
       'Minimum bill ₹500. Show the redemption reference at the counter. Valid 3 months from redeeming.', 10, 1
FROM RewardCategories c
WHERE c.Name = 'Food & Dining'
  AND NOT EXISTS (SELECT 1 FROM RewardItems WHERE PartnerBusinessId = @bid AND FulfilmentType = 'PartnerRedeem')
ORDER BY c.RewardCategoryId LIMIT 1;

-- ── check: the 6 vendors with their login, plan, rewards status and QR ───────────────
SELECT b.BusinessId, b.BusinessName, u.Email AS LoginEmail, u.PasswordHash AS Password, b.Status,
       (SELECT c.CategoryName FROM BusinessCategories bc INNER JOIN Categories c ON c.CategoryId = bc.CategoryId
         WHERE bc.BusinessId = b.BusinessId LIMIT 1) AS Category,
       (SELECT COUNT(*) FROM BusinessServices s WHERE s.BusinessId = b.BusinessId) AS Items,
       (SELECT p.PlanName FROM BusinessSubscriptions s INNER JOIN Plans p ON p.PlanId = s.PlanId
         WHERE s.BusinessId = b.BusinessId AND s.Status = 'Active' LIMIT 1) AS Plan,
       IF(a.IsEnrolled = 1, 'Enrolled', 'Not enrolled') AS Rewards,
       (SELECT q.QrToken FROM MerchantQrCodes q WHERE q.BusinessId = b.BusinessId AND q.IsActive = 1
         ORDER BY q.QrCodeId LIMIT 1) AS QrToken
FROM Businesses b
INNER JOIN Users u ON u.UserId = b.OwnerUserId
LEFT JOIN MerchantLoyaltyAccounts a ON a.BusinessId = b.BusinessId
WHERE u.Email LIKE '%@connectguru.test'
ORDER BY b.BusinessId;

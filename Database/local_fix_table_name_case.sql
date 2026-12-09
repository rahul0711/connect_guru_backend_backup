-- =====================================================================================
-- LOCAL MACHINE ONLY — do NOT run on the live server (it ignores case already).
--
-- Why: the live server uses lower_case_table_names=1, so a dump from it has lowercase
-- table names (users, userroles, …). A local Linux MySQL uses lower_case_table_names=0
-- (case-sensitive), so the code's queries (FROM Users, FROM UserRoles, …) fail with
-- "Table 'connectguru_mobiledatabase.Users' doesn't exist".
--
-- This renames each lowercase table to the name the code uses. Data is untouched.
--
-- How (MySQL Workbench, connected to your LOCAL server):
--   1. Run STEP 1. It returns ONE row with a single RENAME TABLE statement
--      (only tables that exist and are still lowercase are included).
--   2. Copy that statement (right-click the cell → Copy Field), paste it and run it.
--   3. Run STEP 3 to check — every row should show the CamelCase name.
-- =====================================================================================

USE connectguru_mobiledatabase;

-- STEP 1: build the rename statement
SELECT CONCAT('RENAME TABLE ',
              GROUP_CONCAT(CONCAT('`', t.TABLE_NAME, '` TO `', m.proper, '`') SEPARATOR ', '),
              ';') AS run_this
FROM information_schema.TABLES t
JOIN (
          SELECT 'Users' AS proper UNION ALL SELECT 'Roles' UNION ALL SELECT 'UserRoles'
UNION ALL SELECT 'Categories' UNION ALL SELECT 'Businesses' UNION ALL SELECT 'BusinessCategories'
UNION ALL SELECT 'BusinessServices' UNION ALL SELECT 'BusinessImages' UNION ALL SELECT 'BusinessProducts'
UNION ALL SELECT 'BusinessReviews' UNION ALL SELECT 'BusinessFollowers' UNION ALL SELECT 'BusinessInquiries'
UNION ALL SELECT 'BusinessViews' UNION ALL SELECT 'BusinessSubscriptions' UNION ALL SELECT 'SavedBusinesses'
UNION ALL SELECT 'Demands' UNION ALL SELECT 'DemandResponses' UNION ALL SELECT 'DemandViews'
UNION ALL SELECT 'DemandImages' UNION ALL SELECT 'DemandLikes' UNION ALL SELECT 'DemandComments'
UNION ALL SELECT 'Plans' UNION ALL SELECT 'PlanFeatures' UNION ALL SELECT 'Payments'
UNION ALL SELECT 'Advertisements' UNION ALL SELECT 'Notifications'
) m ON LOWER(m.proper) = LOWER(t.TABLE_NAME)
WHERE t.TABLE_SCHEMA = DATABASE()
  AND BINARY t.TABLE_NAME <> BINARY m.proper;

-- STEP 2: paste and run the statement returned above.

-- STEP 3: check
SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() ORDER BY TABLE_NAME;

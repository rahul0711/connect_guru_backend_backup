-- Rollback for 001_design_features.sql — removes ONLY what 001 added.
-- WARNING: deletes all reviews, saved businesses, follows, inquiries, views, products,
-- demand images, likes, comments and notifications created since 001 was applied.

DROP TABLE IF EXISTS Notifications;
DROP TABLE IF EXISTS DemandComments;
DROP TABLE IF EXISTS DemandLikes;
DROP TABLE IF EXISTS DemandImages;
DROP TABLE IF EXISTS BusinessViews;
DROP TABLE IF EXISTS BusinessInquiries;
DROP TABLE IF EXISTS BusinessFollowers;
DROP TABLE IF EXISTS SavedBusinesses;
DROP TABLE IF EXISTS BusinessReviews;
DROP TABLE IF EXISTS BusinessProducts;

ALTER TABLE Advertisements
    DROP KEY IX_Advertisements_Placement_Active,
    DROP COLUMN DisplayOrder,
    DROP COLUMN TargetUrl,
    DROP COLUMN Placement;

ALTER TABLE Demands DROP COLUMN Budget;
ALTER TABLE BusinessServices DROP COLUMN Price;

ALTER TABLE Businesses
    DROP COLUMN WorkingDays,
    DROP COLUMN ClosingTime,
    DROP COLUMN OpeningTime,
    DROP COLUMN WhatsAppNumber,
    DROP COLUMN Website;

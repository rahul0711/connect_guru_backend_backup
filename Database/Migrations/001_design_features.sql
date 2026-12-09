    -- =====================================================================================
-- Connect Guru — Migration 001: features from the UI design (Dec 2026)
-- Target: MySQL 8+/9.x, database ConnectGuru_MobileDatabase
--
-- ADDITIVE ONLY: adds columns and tables, never drops or rewrites existing data.
-- Run this BEFORE deploying the backend version that includes these features —
-- the new backend code reads/writes these columns and will fail without them.
--
-- How to run:
--   mysql -h <host> -u <user> -p ConnectGuru_MobileDatabase < 001_design_features.sql
-- Rollback: 001_design_features_rollback.sql (drops only what this file adds).
-- =====================================================================================

SET NAMES utf8mb4;

-- -------------------------------------------------------------------------------------
-- 1. Business profile: website, WhatsApp, opening hours (Business Details screen:
--    Website / WhatsApp buttons, "Mon - Sat (9:00 AM - 7:00 PM)", "Open Now")
--    WorkingDays = comma-separated day codes, e.g. 'Mon,Tue,Wed,Thu,Fri,Sat'
-- -------------------------------------------------------------------------------------
ALTER TABLE Businesses
    ADD COLUMN Website        VARCHAR(300) NULL AFTER Description,
    ADD COLUMN WhatsAppNumber VARCHAR(20)  NULL AFTER Website,
    ADD COLUMN OpeningTime    TIME         NULL AFTER WhatsAppNumber,
    ADD COLUMN ClosingTime    TIME         NULL AFTER OpeningTime,
    ADD COLUMN WorkingDays    VARCHAR(30)  NULL AFTER ClosingTime;

-- Optional price on services ("Products / Services" quick action)
ALTER TABLE BusinessServices
    ADD COLUMN Price DECIMAL(10,2) NULL AFTER Description;

-- -------------------------------------------------------------------------------------
-- 2. Products (Business Details → "Products" tab)
-- -------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS BusinessProducts (
    ProductId    INT           NOT NULL AUTO_INCREMENT,
    BusinessId   INT           NOT NULL,
    ProductName  VARCHAR(200)  NOT NULL,
    Description  TEXT          NULL,
    Price        DECIMAL(10,2) NULL,
    ImageUrl     VARCHAR(500)  NULL,
    IsActive     TINYINT(1)    NOT NULL DEFAULT 1,
    CreatedAt    DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt    DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (ProductId),
    KEY IX_BusinessProducts_Business (BusinessId),
    CONSTRAINT FK_BusinessProducts_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- 3. Reviews & ratings ("4.5 (25 Reviews)", "Reviews" tab). One review per user per business.
-- -------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS BusinessReviews (
    ReviewId    INT        NOT NULL AUTO_INCREMENT,
    BusinessId  INT        NOT NULL,
    UserId      INT        NOT NULL,
    Rating      TINYINT    NOT NULL,
    Comment     TEXT       NULL,
    CreatedAt   DATETIME   NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt   DATETIME   NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (ReviewId),
    UNIQUE KEY UX_BusinessReviews_Business_User (BusinessId, UserId),
    KEY IX_BusinessReviews_User (UserId),
    CONSTRAINT CK_BusinessReviews_Rating CHECK (Rating BETWEEN 1 AND 5),
    CONSTRAINT FK_BusinessReviews_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE,
    CONSTRAINT FK_BusinessReviews_User     FOREIGN KEY (UserId)     REFERENCES Users (UserId)          ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- 4. Saved businesses (bookmark icon, Profile → "Saved Businesses")
-- -------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS SavedBusinesses (
    SavedBusinessId INT      NOT NULL AUTO_INCREMENT,
    UserId          INT      NOT NULL,
    BusinessId      INT      NOT NULL,
    CreatedAt       DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (SavedBusinessId),
    UNIQUE KEY UX_SavedBusinesses_User_Business (UserId, BusinessId),
    KEY IX_SavedBusinesses_Business (BusinessId),
    CONSTRAINT FK_SavedBusinesses_User     FOREIGN KEY (UserId)     REFERENCES Users (UserId)          ON DELETE CASCADE,
    CONSTRAINT FK_SavedBusinesses_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- 5. Following businesses (Home → "Following" tab)
-- -------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS BusinessFollowers (
    BusinessFollowerId INT      NOT NULL AUTO_INCREMENT,
    UserId             INT      NOT NULL,
    BusinessId         INT      NOT NULL,
    CreatedAt          DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (BusinessFollowerId),
    UNIQUE KEY UX_BusinessFollowers_User_Business (UserId, BusinessId),
    KEY IX_BusinessFollowers_Business (BusinessId),
    CONSTRAINT FK_BusinessFollowers_User     FOREIGN KEY (UserId)     REFERENCES Users (UserId)          ON DELETE CASCADE,
    CONSTRAINT FK_BusinessFollowers_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- 6. Direct inquiries to a business ("Send Inquiry" button; dashboard "Inquiries This Week",
--    "View Inquiries"). Status: New -> Read -> Replied / Closed
-- -------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS BusinessInquiries (
    InquiryId   INT          NOT NULL AUTO_INCREMENT,
    BusinessId  INT          NOT NULL,
    UserId      INT          NOT NULL,
    Message     TEXT         NOT NULL,
    Status      VARCHAR(20)  NOT NULL DEFAULT 'New',
    CreatedAt   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UpdatedAt   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (InquiryId),
    KEY IX_BusinessInquiries_Business_Created (BusinessId, CreatedAt),
    KEY IX_BusinessInquiries_User (UserId),
    CONSTRAINT FK_BusinessInquiries_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE,
    CONSTRAINT FK_BusinessInquiries_User     FOREIGN KEY (UserId)     REFERENCES Users (UserId)          ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- 7. Business profile views (dashboard "125 This Week", Business Analytics)
-- -------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS BusinessViews (
    BusinessViewId BIGINT   NOT NULL AUTO_INCREMENT,
    BusinessId     INT      NOT NULL,
    ViewerUserId   INT      NULL,
    ViewedAt       DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (BusinessViewId),
    KEY IX_BusinessViews_Business_ViewedAt (BusinessId, ViewedAt),
    CONSTRAINT FK_BusinessViews_Business FOREIGN KEY (BusinessId) REFERENCES Businesses (BusinessId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- 8. Demands: budget + photos ("Post Your Requirement": Budget (Optional), Add Photos 0/5)
-- -------------------------------------------------------------------------------------
ALTER TABLE Demands
    ADD COLUMN Budget DECIMAL(12,2) NULL AFTER Description;

CREATE TABLE IF NOT EXISTS DemandImages (
    DemandImageId INT          NOT NULL AUTO_INCREMENT,
    DemandId      INT          NOT NULL,
    ImageUrl      VARCHAR(500) NOT NULL,
    DisplayOrder  INT          NOT NULL DEFAULT 0,
    CreatedAt     DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (DemandImageId),
    KEY IX_DemandImages_Demand (DemandId),
    CONSTRAINT FK_DemandImages_Demand FOREIGN KEY (DemandId) REFERENCES Demands (DemandId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- 9. Feed engagement on requirement posts (like / comment counters on Home feed cards)
-- -------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS DemandLikes (
    DemandLikeId INT      NOT NULL AUTO_INCREMENT,
    DemandId     INT      NOT NULL,
    UserId       INT      NOT NULL,
    CreatedAt    DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (DemandLikeId),
    UNIQUE KEY UX_DemandLikes_Demand_User (DemandId, UserId),
    KEY IX_DemandLikes_User (UserId),
    CONSTRAINT FK_DemandLikes_Demand FOREIGN KEY (DemandId) REFERENCES Demands (DemandId) ON DELETE CASCADE,
    CONSTRAINT FK_DemandLikes_User   FOREIGN KEY (UserId)   REFERENCES Users (UserId)     ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS DemandComments (
    CommentId  INT        NOT NULL AUTO_INCREMENT,
    DemandId   INT        NOT NULL,
    UserId     INT        NOT NULL,
    Comment    TEXT       NOT NULL,
    IsDeleted  TINYINT(1) NOT NULL DEFAULT 0,
    CreatedAt  DATETIME   NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (CommentId),
    KEY IX_DemandComments_Demand_Created (DemandId, CreatedAt),
    KEY IX_DemandComments_User (UserId),
    CONSTRAINT FK_DemandComments_Demand FOREIGN KEY (DemandId) REFERENCES Demands (DemandId) ON DELETE CASCADE,
    CONSTRAINT FK_DemandComments_User   FOREIGN KEY (UserId)   REFERENCES Users (UserId)     ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- 10. In-app notifications (bell icon on Home / dashboards)
--     Type examples: DemandResponse, ResponseAccepted, ResponseRejected, Inquiry, Review,
--                    Comment, BusinessApproved, BusinessRejected, BusinessSuspended, Payment
-- -------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS Notifications (
    NotificationId BIGINT       NOT NULL AUTO_INCREMENT,
    UserId         INT          NOT NULL,
    Title          VARCHAR(200) NOT NULL,
    Message        VARCHAR(1000) NOT NULL,
    Type           VARCHAR(50)  NOT NULL,
    ReferenceType  VARCHAR(50)  NULL,
    ReferenceId    INT          NULL,
    IsRead         TINYINT(1)   NOT NULL DEFAULT 0,
    CreatedAt      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (NotificationId),
    KEY IX_Notifications_User_Read_Created (UserId, IsRead, CreatedAt),
    CONSTRAINT FK_Notifications_User FOREIGN KEY (UserId) REFERENCES Users (UserId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- -------------------------------------------------------------------------------------
-- 11. Advertisements (Admin → "Advertisement Management": Home / Business / Sidebar banners)
--     The table already exists; add placement, link and ordering.
-- -------------------------------------------------------------------------------------
ALTER TABLE Advertisements
    ADD COLUMN Placement    VARCHAR(30)  NOT NULL DEFAULT 'Home' AFTER BannerImageUrl,
    ADD COLUMN TargetUrl    VARCHAR(500) NULL AFTER Placement,
    ADD COLUMN DisplayOrder INT          NOT NULL DEFAULT 0 AFTER TargetUrl,
    ADD KEY IX_Advertisements_Placement_Active (Placement, IsActive);

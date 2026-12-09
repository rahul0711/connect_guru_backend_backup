-- =====================================================================================
-- Connect Guru — Migration 003: create ONLY the 3 demand tables from 001
-- (DemandImages, DemandLikes, DemandComments). Safe to run more than once.
-- Use when 001 ran on live but these three tables were not created
-- (symptom: GET Demands/my, Demands/open, Demands/{id}/comments return 500).
--
-- Step 1 — check which ones are missing:
--   SHOW TABLES LIKE 'Demand%';
--   SHOW COLUMNS FROM Demands LIKE 'Budget';
-- Step 2 — run this file. If MySQL shows an error, send it (usually a foreign-key type mismatch).
-- =====================================================================================
SET NAMES utf8mb4;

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


SHOW TABLES LIKE 'Demand%';

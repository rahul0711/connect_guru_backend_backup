-- =====================================================================================
-- Connect Guru — Data fix 002: image URLs saved without their folder prefix
--
-- Commit 422d710 changed BusinessesController.SaveImageAsync to return only the file name
-- ("guid_name.png") instead of "/images/businesses/guid_name.png". Rows written while that
-- version was live point to a URL the app cannot load. This prefixes those rows.
-- Safe to run more than once (only touches values that don't start with "/" or "http").
-- =====================================================================================

-- Preview first:
SELECT BusinessImageId, BusinessId, ImageUrl
FROM BusinessImages
WHERE ImageUrl NOT LIKE '/%' AND ImageUrl NOT LIKE 'http%';

UPDATE BusinessImages
SET ImageUrl = CONCAT('/images/businesses/', ImageUrl)
WHERE ImageUrl NOT LIKE '/%' AND ImageUrl NOT LIKE 'http%';

SELECT
    Audience,
    COUNT(*) AS TotalProducts,
    COUNT(ExternalParentProductId) AS WithParentId
FROM dbo.Products
WHERE AdvertiserId = '76022'
GROUP BY Audience;
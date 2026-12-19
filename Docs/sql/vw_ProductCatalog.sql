/*
  Contract between this application and the EXISTING product catalogue.
  The app only ever SELECTs from this view; price, stock and activity are never taken from an LLM or from vectors.

  Adapt the body to your real tables. Column names and types below are the contract.
  Run it once in the application database (or point the view at the catalogue database with a 3-part name).
*/
CREATE OR ALTER VIEW dbo.vw_ProductCatalog
AS
SELECT
    CAST(p.Id AS bigint)              AS ProductId,    -- same id used by ProductImages.ProductId
    CAST(p.Title AS nvarchar(500))    AS Title,
    CAST(b.Name AS nvarchar(200))     AS Brand,        -- nullable
    CAST(c.Name AS nvarchar(200))     AS Category,     -- nullable
    CAST(p.ShortDescription AS nvarchar(2000)) AS Description, -- nullable
    CAST(p.Price AS decimal(18, 2))   AS Price,        -- nullable when unknown
    CAST(N'IRR' AS nvarchar(10))      AS Currency,     -- nullable
    CAST(CASE WHEN p.StockQuantity > 0 THEN 1 ELSE 0 END AS bit) AS InStock,
    CAST(CASE WHEN p.IsPublished = 1 AND p.IsDeleted = 0 THEN 1 ELSE 0 END AS bit) AS IsActive,
    CAST(NULL AS nvarchar(max))       AS AttributesJson -- optional: {"color":"black","size":"42"}
FROM dbo.Products AS p                   -- <-- replace with your real catalogue tables
LEFT JOIN dbo.Brands AS b ON b.Id = p.BrandId
LEFT JOIN dbo.Categories AS c ON c.Id = p.CategoryId;
GO

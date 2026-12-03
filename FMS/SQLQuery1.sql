-- 1. Check whether the three monetisation tables exist
SELECT
    name AS TableName
FROM sys.tables
WHERE name IN (
    'PlatformCommissions',
    'ServicePromotions',
    'FreelancerSubscriptions'
);

-- 2. Check their existing columns
SELECT
    TABLE_NAME,
    COLUMN_NAME,
    DATA_TYPE,
    IS_NULLABLE
FROM INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_NAME IN (
    'PlatformCommissions',
    'ServicePromotions',
    'FreelancerSubscriptions'
)
ORDER BY TABLE_NAME, ORDINAL_POSITION;

-- 3. Check whether the migration was recorded
SELECT *
FROM __EFMigrationsHistory
WHERE MigrationId LIKE '%AddFmsMonetization%';
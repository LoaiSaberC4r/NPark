-- Run against the intended database at the pre-separation schema. This script only reads data.
SELECT p.Id, p.Name, p.Salary, p.DurationType, p.IsEnterPriceSchema, p.IsRepeated,
       p.TotalDays, p.TotalHours, p.StartTime, p.EndTime,
       m.Total AS MembershipReferences, o.Total AS ExitOrderReferences,
       c.Total AS DeprecatedConfigurationReferences,
       CASE
           WHEN m.Total > 0 AND o.Total > 0 THEN 'CONFLICT: referenced by memberships and exit tiers'
           WHEN p.IsEnterPriceSchema = 1 AND p.IsRepeated = 1 THEN 'CONFLICT: both legacy flags set'
           WHEN p.IsEnterPriceSchema = 1 AND (m.Total > 0 OR o.Total > 0) THEN 'CONFLICT: entrance tariff has incompatible references'
           WHEN m.Total > 0 AND p.IsRepeated = 1 THEN 'CONFLICT: repeated tariff is used by a membership'
           WHEN o.Total > 0 AND p.IsRepeated = 0 THEN 'CONFLICT: exit tier uses a non-repeated tariff'
           WHEN p.IsEnterPriceSchema = 1 AND p.Salary > 0 AND p.DurationType = 1 AND p.TotalDays = 1
               AND p.TotalHours IS NULL AND p.StartTime IS NULL AND p.EndTime IS NULL THEN 'Entrance (1)'
           WHEN p.IsRepeated = 1 AND p.Salary >= 0 AND p.DurationType = 2 AND p.TotalHours > 0
               AND p.TotalDays IS NULL AND p.StartTime IS NULL AND p.EndTime IS NULL THEN 'Exit (3)'
           WHEN p.IsEnterPriceSchema = 0 AND p.IsRepeated = 0 AND p.Salary >= 0
               AND ((p.DurationType = 1 AND p.TotalDays > 0 AND p.TotalHours IS NULL)
                 OR (p.DurationType = 2 AND p.TotalHours > 0 AND p.TotalDays IS NULL)
                 OR (p.DurationType = 3 AND (p.TotalDays IS NULL OR p.TotalDays > 0) AND p.TotalHours IS NULL))
               AND ((p.StartTime IS NULL AND p.EndTime IS NULL) OR p.EndTime > p.StartTime)
               THEN CASE WHEN m.Total > 0 THEN 'Subscription (2)' ELSE 'REVIEW: unused subscription candidate' END
           ELSE 'CONFLICT: invalid price, flags, duration or time window'
       END AS MigrationAssessment
FROM dbo.PricingSchemes p
CROSS APPLY (SELECT COUNT_BIG(*) FROM dbo.ParkingMemberships WHERE PricingSchemeId = p.Id) m(Total)
CROSS APPLY (SELECT COUNT_BIG(*) FROM dbo.OrderPricingSchemas WHERE PricingSchemaId = p.Id) o(Total)
CROSS APPLY (SELECT COUNT_BIG(*) FROM dbo.ParkingSystemConfigurations WHERE PricingSchemaId = p.Id) c(Total)
ORDER BY p.Name, p.Id;

-- Show all affected order rows for non-positive or duplicate positions.
SELECT o.Id, o.PricingSchemaId, o.[Count]
FROM dbo.OrderPricingSchemas o
JOIN (
    SELECT [Count] FROM dbo.OrderPricingSchemas
    GROUP BY [Count] HAVING [Count] <= 0 OR COUNT_BIG(*) > 1
) invalid ON invalid.[Count] = o.[Count]
ORDER BY o.[Count], o.Id;

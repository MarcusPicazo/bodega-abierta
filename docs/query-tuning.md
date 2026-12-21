# Query tuning — impact report

`GET /api/v1/reports/impact?from=&to=` (Phase 6) answers "how much food did this food bank rescue,
hand out and throw away between two dates" from the stock ledger (`StockMovements`, ADR 0002). This
note records the query, the index it relies on and how to check the plan. Figures below are expected
plans, not measurements from a production database: there is none yet. Re-check them with real data
during the pilot.

## The query

`ImpactReportService` runs **one** aggregate query. EF Core generates roughly:

```sql
SELECT [i].[Unit], [s].[Type], COALESCE(SUM([s].[Quantity]), CAST(0 AS bigint)) AS [Quantity]
FROM [StockMovements] AS [s]
INNER JOIN (
    SELECT [i0].[Id], [i0].[Unit] FROM [InventoryLots] AS [i0] WHERE [i0].[FoodBankId] = @tenant
) AS [i] ON [s].[InventoryLotId] = [i].[Id]
WHERE [s].[FoodBankId] = @tenant                       -- tenant query filter
  AND [s].[OccurredAt] >= @start AND [s].[OccurredAt] < @endExclusive
  AND [s].[Type] IN (N'Intake', N'Allocation', N'Release', N'Waste')
GROUP BY [i].[Unit], [s].[Type]
```

- At most 2 units × 4 types = **8 rows** travel to the API. Everything else (kg, waste %, rations,
  CO₂e) is arithmetic in `ImpactCalculator`, which is unit tested without a database.
- Quantities are `bigint` base units (grams or pieces), so `SUM` is exact: no rounding in SQL.
- `@start` / `@endExclusive` are local midnights in `America/Mexico_City` converted to instants. A
  `datetimeoffset` comparison is sargable (SQL Server compares the UTC instant), and the half-open range
  `[from 00:00, to + 1 day 00:00)` avoids the classic "23:59:59.999" bug.
- The `Type` filter is written as explicit `OR`s in LINQ so that SQL Server gets literal values it can
  turn into seek ranges.
- `Unit` comes from the lot (copied from the product at receipt, so history does not change if the
  catalog does). That is the reason for the join.

## The index

```
IX_StockMovements_FoodBankId_Type_OccurredAt
  KEY     (FoodBankId, Type, OccurredAt)
  INCLUDE (Quantity, InventoryLotId)          -- InventoryLotId added by migration ImpactReportIndex
```

Expected plan:

1. **Index Seek** on `IX_StockMovements_FoodBankId_Type_OccurredAt` with four seek ranges, one per
   type: `FoodBankId = @tenant AND Type = 'Intake' AND OccurredAt >= @start AND OccurredAt < @end`, and so
   on. No residual predicate, no rows from other food banks are read.
2. The index is **covering**: `Quantity` and `InventoryLotId` are in `INCLUDE`, so there is no Key Lookup
   into the clustered index. Before migration `ImpactReportIndex` the index only included `Quantity`,
   and every movement in the range needed a lookup to find its lot.
3. **Join** to `InventoryLots` on its clustered primary key. For short ranges the optimizer picks Nested
   Loops with a clustered seek per movement; for a full year it usually switches to a Hash Match over a
   scan of the food bank's lots. Both are fine at food-bank scale (thousands of lots per year).
4. **Hash/Stream Aggregate** down to at most 8 groups.

Why the key starts with `FoodBankId`: every query in a multi-tenant table is filtered by tenant first
(ADR 0001), and food banks never share rows. `Type` comes before `OccurredAt` because the report always
filters by a short list of types, and an equality column must precede the range column for the seek to
use both.

Alternatives considered:

- **Denormalize `Unit` into `StockMovements`.** It would remove the join, but it is one more column that
  must stay in sync with the lot, in an append-only table that is never updated. Not worth it at this scale.
- **A pre-aggregated daily table / indexed view.** Faster for multi-year dashboards, but it adds write
  cost to every movement and the offline sync path. Revisit if the report becomes slow with real data.
- **Columnstore index.** Ideal for analytics over millions of rows, overkill for one food bank. Note that
  it is not available in every SQL Server edition, and the database may move to PostgreSQL (ADR 0003).

## How to check it

With the API running against the local SQL Server (`docker compose up -d`), capture the SQL from the
Development log (`Microsoft.EntityFrameworkCore.Database.Command` is logged at Information level there;
parameter values are never logged), then in SSMS or Azure Data Studio:

```sql
SET STATISTICS IO, TIME ON;
-- paste the query, with @tenant/@start/@endExclusive declared
-- and turn on "Include Actual Execution Plan"
```

What to look for: an Index Seek (not Scan) on `IX_StockMovements_FoodBankId_Type_OccurredAt`, **no Key
Lookup**, and logical reads on `StockMovements` that grow with the number of movements in the period,
not with the size of the table.

If the database moves to PostgreSQL (ADR 0003), the equivalent is a B-tree index on
`("FoodBankId", "Type", "OccurredAt") INCLUDE ("Quantity", "InventoryLotId")` (PostgreSQL 11+), and the
plan should show an Index Only Scan; check it with `EXPLAIN (ANALYZE, BUFFERS)`.

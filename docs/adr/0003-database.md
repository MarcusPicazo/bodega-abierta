# ADR 0003 — Database engine: stay on SQL Server or move to PostgreSQL

- **Status:** Proposed (to be decided by the maintainer)
- **Date:** 2026-12-21

## Context

ADR 0001 chose EF Core + SQL Server. Bodega Abierta is run by RapiJazz, a civil association in
formation with no budget, and the plan is to host one shared database for the pilot food bank and later
for 8–10 food banks (one tenant column, ADR 0001). The database is the one piece of infrastructure that
costs money every month whether or not anyone uses the system, so its cost matters more than any other.

The data is small. A food bank records a few thousand intakes and distributions a year; even at 50,000
stock movements per bank per year, ten banks produce well under 1 GB of rows per year. Neither engine's
size limits are a constraint at this scale; the question is **price, operations and portability**.

There is no production data yet. That makes this the cheapest moment to change engines: today a switch
means new migrations; after the pilot it means migrating real inventory and a real ledger.

## Options and what they cost

List prices in USD per month, checked on 2026-12-21. They change often and depend on region; treat them
as orders of magnitude and confirm in each provider's calculator before deciding. The API host (a small
container or VM) costs roughly the same with either engine and is left to ADR 0004 (hosting).

| Option | Engine | Monthly cost (pilot) | Notes |
|---|---|---|---|
| Azure SQL Database, free offer | SQL Server | $0 within the allowance | 100,000 vCore-seconds, 32 GB data and 32 GB backup per database per month, up to 10 databases per subscription, for the life of the subscription. When the allowance runs out the database either pauses until next month or bills at serverless rates. No SLA on the free amount. [1][2] |
| Azure SQL Database, serverless / Basic DTU | SQL Server | a few dollars and up | The pricing page did not render prices when checked [3]; a 2025 user report quotes about $4.78/month for a small serverless database [4]. Confirm in the calculator. |
| SQL Server Express on our own VM | SQL Server | $0 license + the VM | Free edition; SQL Server 2025 Express allows 50 GB per database, the lesser of 1 socket / 4 cores, and a 1,410 MB buffer pool. **No SQL Server Agent**, so backups must be scheduled outside SQL Server [5]. SQL Server on Linux needs at least 2 GB of RAM, so the VM is larger than PostgreSQL needs. |
| Neon (serverless PostgreSQL) | PostgreSQL | $0 (Free) or roughly $5 (Launch) | Free plan: 100 CU-hours and 1 GB per project, 6-hour restore window. Launch: $0.106 per CU-hour and $0.35 per GB-month, no minimum, restore window up to 7 days; scales to zero when idle [6]. A warehouse open 8 h a day at the smallest size is about 44 CU-hours a month. |
| Supabase | PostgreSQL | $0 (Free) or $25 (Pro) | Free: 500 MB, pauses after a week of inactivity, no automatic backups. Pro: $25/month with daily backups kept 7 days [7]. The free plan is not suitable for production. |
| Azure Database for PostgreSQL, Burstable B1ms | PostgreSQL | about $12–16 + storage | US regions, on demand [8]. Managed backups and point-in-time restore. |
| DigitalOcean Managed PostgreSQL | PostgreSQL | from $15 | 1 GiB node; daily backups and point-in-time recovery for 7 days included [9]. |
| PostgreSQL on our own VM (next to the API) | PostgreSQL | $0 extra | Runs comfortably in a 1 GB VM; backups and upgrades are our job. |

Grants: Microsoft offers approved nonprofits a $2,000 Azure grant, which must be activated within 90 days
and covers first-party Azure services including databases [10]. RapiJazz is not yet a constituted
association, so it should not count on that grant now; if it is approved later, it would cover Azure SQL
Database or Azure Database for PostgreSQL alike.

**Reading of the table.** For the pilot both engines can cost $0: Azure SQL Database's free offer, or Neon's
free plan. The difference shows up as soon as the free allowance is not enough or the system grows to
several food banks: PostgreSQL is offered by many providers with cheap entry tiers (and runs in a small VM
if needed), while SQL Server outside Azure means either the Express edition's limits and a larger VM, or
paid licenses. PostgreSQL also has no license that a public institution (DIF, an alcaldía) would have to
buy to run its own copy, which matters for a Digital Public Good.

The 100,000 vCore-seconds of the Azure free offer are about 28 vCore-hours. Serverless SQL Database runs
at a minimum of 0.5 vCore while active, so that is roughly 55 active hours a month: enough for a demo, but
a warehouse that uses the system all day will exceed it and start paying serverless rates.

## What a move to PostgreSQL would change in this repository

Everything goes through EF Core, so the domain and application layers barely change. The SQL
Server-specific pieces found in the code today:

| Area | Today (SQL Server) | With PostgreSQL (Npgsql) |
|---|---|---|
| Provider | `Microsoft.EntityFrameworkCore.SqlServer`, `UseSqlServer(..., EnableRetryOnFailure())` | `Npgsql.EntityFrameworkCore.PostgreSQL`, `UseNpgsql(..., EnableRetryOnFailure())` |
| Optimistic concurrency | `IVersioned.RowVersion` is `byte[]` mapped to `rowversion` by convention in `BodegaAbiertaDbContext` | PostgreSQL has no `rowversion`; Npgsql maps a `uint` property to the `xmin` system column as the concurrency token [11]. `IVersioned`, `VersionedEntity`, `VersionToken` and the ETag format change from `byte[]` to `uint`. The PWA has not been built yet, so no client depends on the format. |
| Time zones | `datetimeoffset` keeps the offset that was sent (`-06:00`) | `timestamptz` stores UTC only, and Npgsql rejects a `DateTimeOffset` with a non-zero offset. Values must be converted to UTC before saving, and code that reads the local date from the stored offset (`DonationIntake.AddLot` uses `ReceivedAt.DateTime`; `PickupSlot.PickupDate` uses `StartsAt.DateTime`) must convert to `America/Mexico_City` explicitly. This overlaps with an open `TODO(Marcus)` about local pickup dates (`RuleEdgeCaseTests`), which would become a requirement. |
| Check constraints | T-SQL with brackets: `[Quantity] <> 0`, `ISJSON([ParametersJson]) = 1` | Quoted identifiers: `"Quantity" <> 0`; store `ParametersJson` as `jsonb`, which validates JSON by itself. |
| Filtered unique index | `HasFilter("[Status] = 'Active'")` (one Active policy per food bank) | Partial index: `HasFilter("\"Status\" = 'Active'")`. |
| Covering indexes | `IncludeProperties` | Supported by Npgsql (`INCLUDE`, PostgreSQL 11+). |
| Case sensitivity | Default collation is case-insensitive: the unique product name per food bank treats "Frijol" and "frijol" as the same | Case-sensitive by default. Use a case-insensitive nondeterministic collation or `citext` for `Products.Name` (and for the donor search `TODO(Marcus)`, `ILike`/collation instead of `Contains`). |
| Unique-violation handling | `ProblemDetailsExceptionHandler` checks `SqlException` numbers 2601/2627 → 409 | Check `PostgresException.SqlState == "23505"`. |
| Migrations | 6 SQL Server migrations, one with T-SQL data conversion (`InventoryLedger`) | Start a fresh `InitialCreate` for PostgreSQL (no production data to convert). Keep the SQL Server history in git. |
| Tests | `Testcontainers.MsSql`, SQL Server 2022 image | `Testcontainers.PostgreSql` (`postgres:17` image); the container starts in seconds instead of ~20 s, which speeds up CI. |
| Local development | `docker-compose.yml` with SQL Server on port 1434 | PostgreSQL container (for example on port 5433). |
| Health check | `AddDbContextCheck` | Unchanged. |
| Impact report query | Index plan in `docs/query-tuning.md` | Same shape; check with `EXPLAIN (ANALYZE, BUFFERS)` (already noted there). |

Estimated effort: one focused pull request (provider, concurrency, UTC handling, new initial migration,
Testcontainers, compose, CI), mostly mechanical, with the UTC/local-date change as the only part that
touches business rules.

## Risks

- **Concurrency token semantics.** `xmin` changes on every update of the row, like `rowversion`, but it is a
  32-bit transaction id that wraps around; that is harmless for an optimistic check but it is not a
  global ordering, so it must never be used to sort.
- **Date bugs.** The UTC conversion is the change most likely to introduce subtle errors (a pickup on the
  wrong day). It needs explicit tests around midnight in Mexico City, which is also what the open
  `TODO(Marcus)` asks for.
- **Case sensitivity.** A missed collation would let duplicates such as "Leche" and "leche" into the catalog.
- **Team knowledge.** The maintainer's other projects use SQL Server (ADR 0001). PostgreSQL is widely
  taught and documented, but it is one more thing to learn; contributors from universities are as likely
  to know PostgreSQL as SQL Server.
- **Staying on SQL Server** has its own risk: if the Azure free allowance is exceeded and no grant is
  available, the cheapest paid paths are a larger self-managed VM with Express (no Agent, manual backups) or
  paid Azure tiers.

## Recommendation (proposed)

**Move to PostgreSQL (EF Core + Npgsql) before the pilot**, in one pull request, with Neon (or another
managed PostgreSQL with point-in-time restore) for staging and the pilot, and leave the choice of host to
ADR 0004.

Reasons, in order: there is no production data, so the move is cheap now and expensive later; the database
is the only recurring cost and PostgreSQL has more and cheaper hosting options, including $0 to about $5 a
month for the pilot; there is no license cost for any food bank or public institution that wants to run its
own copy; and the code changes are well understood (table above).

Reasons that would justify staying on SQL Server: RapiJazz obtains the Microsoft nonprofit grant and decides
to host everything on Azure anyway, or the maintainer prefers to keep one engine across all his projects.
If so, the pilot can start on the Azure SQL Database free offer and this ADR should be marked Rejected with
that reason.

Nothing in the code changes until the maintainer accepts this ADR.

## Sources

1. Microsoft Learn, "Azure SQL Database free offer" (free tier overview): https://learn.microsoft.com/en-us/azure/azure-sql/database/free-tier?view=azuresql
2. Microsoft Learn, "Azure SQL Database free offer FAQ" (updated 2026-11-18): https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer-faq
3. Azure SQL Database pricing (single database): https://azure.microsoft.com/en-us/pricing/details/azure-sql-database/single/
4. Microsoft Q&A, "Azure database monthly costs for basic database" (2025-07-10): https://learn.microsoft.com/en-my/answers/questions/4371396/azure-database-monthly-costs-for-basic-database
5. Microsoft Learn, "Editions and supported features of SQL Server 2025": https://learn.microsoft.com/en-us/sql/sql-server/editions-and-components-of-sql-server-2025
6. Neon pricing: https://neon.com/pricing
7. Supabase pricing: https://supabase.com/pricing
8. Bytebase, B1ms pricing for Azure Database for PostgreSQL Flexible Server (updated 2026-11-16): https://www.bytebase.com/dbcost/azure-flexible/instance/B1ms/
9. DigitalOcean, PostgreSQL pricing: https://docs.digitalocean.com/products/databases/postgresql/details/pricing/
10. Microsoft Q&A, "Adding non-profit Azure grant of $2,000" (2026-02-26): https://learn.microsoft.com/en-us/answers/questions/5789940/adding-non-profit-azure-grant-of-2-000
11. Npgsql EF Core provider, "Concurrency tokens": https://www.npgsql.org/efcore/modeling/concurrency.html

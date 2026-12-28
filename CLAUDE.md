# Bodega Abierta — Core API (.NET)

Project rules for every AI coding session (Claude Code or similar) in this repository. Human
contributors: see `CONTRIBUTING.md` and `docs/arquitectura.md`.

## Context
Bodega Abierta is an open-source (Apache-2.0) warehouse management system for Mexican food banks, a
project of RapiJazz (a civil association in formation). This repo is the **C# / ASP.NET Core API**
(ADR 0001) plus the offline-first PWA in `web/` (Next.js + TypeScript), which only talks to the API over
HTTP and shares no code with it.

## Non-negotiable rules
- Never commit secrets, connection strings or real personal data. Use `user-secrets` and `.env`.
- Never claim in code, seed data, docs or UI text that RapiJazz is a *donataria autorizada*, issues
  tax-deductible receipts, or holds any official certification or folio. It does not yet.
- Every tenant-owned entity implements `ITenantOwned`. Do not use `IgnoreQueryFilters` without a
  comment explaining why. Query filters protect reads only; writes need the SaveChanges guard.
- Personal data (names, phones, emails, addresses of beneficiaries and donors) is protected under
  Mexico's LFPDPPP (2025). Collect the minimum and keep it out of logs and audit snapshots.
- No logic in controllers. Domain rules live in `Domain`, use cases in `Application`.
- Async + `CancellationToken` everywhere.
- Business errors are `DomainRuleException` with a stable `code` (e.g. `lot.expiry_required`); the PWA
  depends on these codes, so never rename an existing one.
- Every behavior change ships with tests. Schema changes ship with their EF Core migration.
- `TODO(name):` comments are tasks reserved for a person to write by hand. Do not implement them unless
  that person explicitly asks you to; you may review their code.

## Stack
- .NET 10 (LTS), ASP.NET Core controllers, `Asp.Versioning.Mvc` (`/api/v1/...`), OpenAPI
- EF Core + SQL Server (Docker, host port 1434), migrations in `Infrastructure/Persistence/Migrations`
- FluentValidation, RFC 9457 ProblemDetails
- xUnit v3 + NSubstitute + FluentAssertions, Testcontainers.MsSql
- Health checks (`/health`), GitHub Actions CI; Serilog and OpenTelemetry planned in Phase 6

## Solution layout
```
src/BodegaAbierta.Api              controllers, auth, tenancy, HTTP concerns
src/BodegaAbierta.Application      services per use case, contracts, validators, rules engine
src/BodegaAbierta.Domain           entities and business rules, no EF/ASP.NET references
src/BodegaAbierta.Infrastructure   DbContext, configurations, migrations, audit interceptor
tests/BodegaAbierta.UnitTests
tests/BodegaAbierta.IntegrationTests
web/                               PWA (see web/README.md)
docs/adr/, docs/arquitectura.md
```

## Domain
- **FoodBank** (tenant), **StorageLocation**, **Donor**, **Product** (category, unit, perishable flag)
- **DonationIntake**: donor, lines → one **InventoryLot** per line (quantity, expiry, location, status)
- **Beneficiary** (organization or household), **Distribution** (FEFO-allocated lots, beneficiary, pickup slot)
- **PickupSlot**: date/time window with capacity
- **PolicySet** / **PolicyRule**: versioned rules per food bank
- **AuditEntry**: written automatically by `AuditSaveChangesInterceptor` (before/after JSON, actor, timestamp)

## Rules engine
PolicySets move Draft → PendingApproval → Active → Retired, approved by a `Coordinator` who did not
submit them; at most one Active per food bank. Each rule type is an `IPolicyRuleEvaluator` strategy:
`FefoAllocation`, `ExpiryAlert`, `PickupWindow`, `BeneficiaryLimit`, `DonorDropOffHours`.
`POST /api/v1/policies/evaluate` is a dry run returning `{ allowed, violations[], allocation[] }`.

## Inventory ledger (ADR 0002, Accepted)
- Stock is the append-only `StockMovement` table: signed integer base units (grams for kg, whole pieces
  for units, see `StockQuantity`), never updated or deleted; fix mistakes with a compensating movement.
- Every quantity change goes through `InventoryLot` (`Allocate`, `RecordFromDevice`, private `Record`),
  which appends the movement and updates `QuantityOnHand`, a **cache** of the balance in the same
  transaction. Never assign `QuantityOnHand` directly. `GET /api/v1/inventory-lots/{id}/movements`
  recomputes the balance from the ledger.
- `ClientMovementId` is unique per food bank: re-sent movements are no-ops. Offline movements are never
  rejected for a negative balance; `HasNegativeBalance` flags them for reconciliation.
- Offline sync: `POST /api/v1/sync/movements` (`SyncService`, one result per movement, Waste / Allocation /
  Adjustment only). Intakes are idempotent through the optional `id` of `POST /api/v1/donation-intakes`.
  Negative lots: `GET /api/v1/inventory-lots/conflicts`.
- Stock movements are not copied into `AuditEntries`: the ledger is their audit trail.

## Pending decisions
- **Database:** possible move from SQL Server to PostgreSQL (Npgsql) to cut hosting costs. Evaluated in
  `docs/adr/0003-database.md` (Proposed, recommends PostgreSQL before the pilot). Not decided: do not
  migrate until the maintainer marks it Accepted.

## Authentication (done)
- JWT access tokens (15 min, claims `sub`, `role`, `food_bank_id`, no personal data) + rotating refresh
  tokens stored as SHA-256 hashes (`AuthService`, `UserService`, `Api/Auth`). Roles: `Warehouse`,
  `Coordinator`, `Donor` (`UserRole`). Policies `Staff`, `Coordinator`, `ImpactReaders`; the fallback policy
  requires a signed-in user, so every new endpoint must name its policy (or `[AllowAnonymous]` on purpose).
- `TenantClaimGuardMiddleware` rejects an `X-FoodBank-Id` that differs from the token's food bank (403
  `tenant.mismatch`). Making the claim resolve the tenant is a `TODO(Marcus)` in `HttpTenantContext`.
- `UserAccount` and `RefreshToken` are never copied into `AuditEntries`. The signing key is a secret
  (`Auth:Jwt:SigningKey`). Dev headers (`X-User-Id`, `X-User-Roles`) work only in Development/Testing.
- A `Donor` account may be linked to a `Donor` row (`UserAccount.DonorId`); `GET /api/v1/donor-portal` returns
  only that donor's donations. The donor id never comes from the request.
- ARCO rights: `PersonalDataService` (`GET .../personal-data`, `POST .../anonymize` on donors and
  beneficiaries, Coordinators only). A new column or table with personal data must be added there and to
  `docs/privacidad.md`.
- Still open from prompt 7: the SaveChanges write guard (`TODO(Marcus)`) and audit masking of donor contact data (`TODO(Marcus)`).

## Reporting and observability (Phase 6, done)
- `GET /api/v1/reports/impact?from=&to=` → kg rescued / distributed / wasted, waste %, equivalent rations,
  CO₂e estimate. One aggregate query in `ImpactReportService`, formulas in `ImpactCalculator`; factors in
  `ImpactReportOptions` (config section `ImpactReport`). Plan and index in `docs/query-tuning.md`.
- Serilog (`Api/Observability`) and OpenTelemetry (`OTEL_EXPORTER_OTLP_ENDPOINT`); app traces/metrics
  through `BodegaTelemetry`. Never put personal data in log properties or span tags.
- Operator commands (`Api/Operations`): `dotnet BodegaAbierta.Api.dll migrate | create-food-bank "<name>" | seed-demo`.
- `docker-compose.demo.yml` runs everything with fictional data; the CI job `full-stack` tests that stack in a browser.
- Hosting is not decided (ADR 0004, Proposed). Do not deploy or create paid accounts.
- Operations: `docs/runbook.md`. Unattended sessions log their decisions in `docs/bitacora.md`.

## PWA (`web/`)
- Checks: `npm run lint`, `npm run typecheck`, `npm test`, `npm run build && npm run e2e` (mock API).
- Everything captured goes through `lib/outbox.ts` (device first, then server). Never call the API directly for a
  donation, delivery, waste or count. Reads go through `useLoad`, which keeps the last answer in IndexedDB.
- New screens are static (ids in the query string) and listed in `lib/routes.ts`, or they will not open offline.
- UI text is Spanish, for warehouse staff; API codes are translated in `lib/errors.ts`.
- A change to an API contract also changes `lib/types.ts` and `mock/server.mjs`.

## Phases
1–6 done (skeleton, inventory intake, policies + audit, rules engine + distributions, tests, impact
report + observability + runbook). Still open: the SaveChanges tenant write guard (a `TODO(Marcus)`).
ADR 0003 (database) is Proposed; JWT authentication, ARCO endpoints, offline sync and the PWA are done. The PWA
uses the brand (purple #6741D9, Inter) but was built without the Stitch screens: when they reach `design/`,
compare them.

## Conventions
One commit per logical change, conventional messages (`feat:`, `fix:`, `docs:`), work on a branch and
open a pull request; `main` only changes through reviewed PRs with green CI.

## Working environment
- Work happens in **Claude Code on the web (cloud sessions)**, not on a local machine.
- **One branch and one pull request per task.** Do not mix unrelated changes in the same PR.
- The cloud environment has **no Docker**, so the integration tests (`tests/BodegaAbierta.IntegrationTests`,
  which use Testcontainers.MsSql) run **only in GitHub Actions**. Locally run only the unit tests:
  `dotnet test tests/BodegaAbierta.UnitTests`. Check the PR's CI for integration results.
- If the .NET 10 SDK is missing, install it with `apt-get install -y dotnet-sdk-10.0` (the
  `dot.net` install script is blocked by the network policy); `global.json` rolls forward to it.

# Bodega Abierta — Core API

[![CI](https://github.com/MarcusPicazo/bodega-abierta/actions/workflows/ci.yml/badge.svg)](https://github.com/MarcusPicazo/bodega-abierta/actions/workflows/ci.yml)
[![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)

**English** · [Español](README.es.md)

Open-source (Apache-2.0) warehouse management API for Mexican food banks, a project of RapiJazz
(a civil association in formation). The offline-first app used in the warehouse is in [`web/`](web/README.md)
and consumes this API.

> Status: **Phase 6** — impact report over the append-only stock ledger, structured logs (Serilog),
> OpenTelemetry traces and metrics, and an operations runbook. On top of Phases 1–5: multi-tenancy,
> inventory intake, versioned policies with approval, audit trail, rules engine with FEFO distributions,
> and the test suite (unit tests per rule, tenant isolation per endpoint).

## API (v1)

Every `/api/v1/...` call needs a signed-in user (`Authorization: Bearer <access token>`) and the
`X-FoodBank-Id` header, which must be the user's own food bank (another one gets 403 `tenant.mismatch`).

| Resource | Endpoints |
|---|---|
| `donors` | `POST`, `GET` (paged), `GET {id}`, `PUT {id}` (requires `If-Match`) |
| `products` | `POST`, `GET` (paged, `?category=`), `GET {id}`, `PUT {id}` (requires `If-Match`) |
| `storage-locations` | `POST`, `GET` |
| `donation-intakes` | `POST` (creates one inventory lot per line, all or nothing), `GET {id}` |
| `inventory-lots` | `GET` (FEFO order; `?productId=&status=&expiringOnOrBefore=`), `GET {id}` |
| `policies` 🔒 | `POST` (draft, optional `copyFromPolicySetId`), `GET`, `GET active`, `GET {id}`, `PUT {id}`, `POST {id}/submit`, `POST {id}/approve` 👑, `POST {id}/reject` 👑 |
| `audit-entries` 👑 | `GET` (`?entityType=&entityId=`) |
| `policies/evaluate` 🔒 | `POST` dry run → `{ allowed, policySetId, policySetVersion, violations[], allocation[] }` |
| `beneficiaries` | `POST`, `GET` (paged), `GET {id}` |
| `pickup-slots` 🔒 | `POST` (checked against `PickupWindow`), `GET` (`?from=&to=`), `GET {id}` |
| `distributions` 🔒 | `POST` (FEFO allocation + slot booking; 422 with `violations`, 409 on concurrent stock/slot changes), `GET {id}` |
| `inventory-lots/expiry-alerts` | `GET` lots expiring within the Active policy's `ExpiryAlert` days |
| `inventory-lots/{id}/movements` | `GET` the lot's ledger and the balance recomputed from it |
| `auth` 🌐 | `POST login`, `POST refresh` (rotates the refresh token), `POST logout`, `POST bootstrap` (first Coordinator of a food bank) |
| `users` 👑 | `POST` (in the caller's food bank), `GET` |
| `reports/impact` 🧾 | `GET ?from=&to=` (local dates, inclusive) → kg rescued / distributed / wasted, waste %, equivalent rations, estimated CO₂e |
| `donors/{id}`, `beneficiaries/{id}` 👑 (ARCO rights) | `GET personal-data`, `POST anonymize` (requires `If-Match`); see [privacy](docs/privacidad.md) |
| `sync/movements` 🔒 | `POST` movements captured offline → one result per movement; safe to resend |
| `inventory-lots/conflicts` 🔒 | `GET` lots with a negative balance that need a count |
| `distributions` 🔒 (follow-up) | `GET` (`?status=&from=&to=`), `POST {id}/pickup` |
| `food-bank` 🧾 | `GET` the name of the caller's food bank |
| `donor-portal` | `GET ?from=&to=` the caller's own donations (`Donor` only) |

### Rules engine

Each rule type is a strategy (`IPolicyRuleEvaluator`) with typed JSON parameters, validated when a
policy set is created or edited:

| Rule | Parameters (example) | Applies to |
|---|---|---|
| `FefoAllocation` | `{}` | distributions: a hand-picked lot must not skip an earlier-expiring one |
| `ExpiryAlert` | `{"daysBeforeExpiry":3}` | distributions (warning only) and `expiry-alerts` |
| `PickupWindow` | `{"days":["Tuesday","Thursday"],"open":"09:00","close":"14:00","maxSlotCapacity":40}` | pickup slots and distributions |
| `BeneficiaryLimit` | `{"maxKg":25,"periodDays":7}` | distributions (kilogram products only) |
| `DonorDropOffHours` | `{"days":["Monday","Friday"],"open":"08:00","close":"12:00"}` | donation intakes |

Times are local to `timeZone` (default `America/Mexico_City`). Built-in checks (stock, slot capacity,
inactive beneficiary, slot in the past) apply even without an Active policy.

### Authentication and roles

`POST /api/v1/auth/login` with `{ "email", "password" }` returns a 15-minute JWT access token and a
single-use refresh token (stored only as a SHA-256 hash; each use rotates it, and replaying an old one
signs the whole session out). The token carries the user id, role and food bank, and no personal data.

| Role | Can |
|---|---|
| `Warehouse` (bodeguero) | everything marked 🔒: donors, products, intakes, lots, beneficiaries, pickup slots, distributions, drafting and submitting policies, the impact report |
| `Coordinator` (coordinador / gerente) | everything a warehouse user can, plus 👑: approving or rejecting policies, users, audit log, creating storage locations |
| `Donor` (donante) | only 🧾: the impact report |

🌐 anonymous (rate limited) · 🔒 `Warehouse` or `Coordinator` · 👑 `Coordinator` only · 🧾 any role.
Endpoints without a policy still require a signed-in user (fallback policy). Development and Testing
also accept the `X-User-Id` / `X-User-Roles` headers as a shortcut; they are ignored in any other
environment. The first Coordinator of a food bank is created with `POST /api/v1/auth/bootstrap` (see the
[runbook](docs/runbook.md)).

Policy sets move Draft → PendingApproval → Active → Retired (rejection sends PendingApproval back to
Draft). The submitter cannot approve their own version, and a filtered unique index guarantees at most
one Active version per food bank. Every create/update/delete is recorded in `AuditEntries` by an EF
Core `SaveChangesInterceptor` (changed values before/after as JSON, actor, timestamp) in the same transaction.

Errors are RFC 9457 ProblemDetails: 400 validation, 404 not found, 409 duplicate, 412 stale
`If-Match`, 422 business rule (with a `code`, e.g. `lot.expiry_required`), 428 missing `If-Match`.

### Impact report

`GET /api/v1/reports/impact?from=2026-01-01&to=2026-12-31` is one aggregate query over `StockMovements`
(plan and index in [docs/query-tuning.md](docs/query-tuning.md)). Kilograms only count products measured
in kilograms; products counted by unit are reported as `units*`. Rations and CO₂e are **estimates** from
two configurable factors (`ImpactReport:KilogramsPerRation`, default 0.5 kg; `ImpactReport:Co2eKgPerKgFood`,
default 2.5), and the response always includes the factors it used.

## Observability

- **Logs:** Serilog, one JSON object per line outside Development, readable text in Development. Levels
  come from the `Serilog` configuration section.
- **Traces and metrics:** OpenTelemetry (ASP.NET Core, HttpClient, .NET runtime and the app's own
  `BodegaAbierta` source/meter). Set `OTEL_EXPORTER_OTLP_ENDPOINT` to export them to any OTLP backend.
- **Personal data stays out:** request logs omit the query string, EF Core never logs parameter values,
  and the OpenTelemetry HTTP instrumentation redacts query values (LFPDPPP).
- **Operations:** deploy, migrate, back up, restore and diagnose in [docs/runbook.md](docs/runbook.md).

## Try everything with fictional data

With Docker only (database, API and app):

```bash
cp .env.example .env            # then choose the values
docker compose -f docker-compose.demo.yml up --build
```

Open http://localhost:3000 and sign in as `coordinacion@example.org`, `bodega@example.org` or
`donante@example.org`, with the `DEMO_PASSWORD` you chose.

## Run locally

Requirements: .NET 10 SDK, Docker, `dotnet-ef` (`dotnet tool install -g dotnet-ef`).

```bash
cp .env.example .env            # then set a strong MSSQL_SA_PASSWORD
docker compose up -d            # SQL Server on localhost:1434 (container: bodega-abierta-sql)

dotnet user-secrets set "ConnectionStrings:BodegaAbierta" \
  "Server=localhost,1434;Database=BodegaAbierta;User Id=sa;Password=<your password>;TrustServerCertificate=True" \
  --project src/BodegaAbierta.Api

dotnet ef database update -p src/BodegaAbierta.Infrastructure -s src/BodegaAbierta.Api
dotnet run --project src/BodegaAbierta.Api --launch-profile http
curl http://localhost:5194/health
```

## Test

```bash
dotnet test   # integration tests start their own SQL Server container via Testcontainers
```

## Multi-tenancy

Every tenant-owned entity implements `ITenantOwned`. `BodegaAbiertaDbContext` adds a named global
query filter (`Tenant`) on `FoodBankId` to all of them. The tenant comes from the `X-FoodBank-Id`
request header, and for a signed-in user it must match the `food_bank_id` claim of the token; with no
tenant, queries return nothing. See `docs/adr/0001-dotnet-backend.md`.

Query filters only protect reads. A write guard in `SaveChangesAsync` is still pending (see the
skipped test in `TenantIsolationTests`).

## Roadmap

| Phase | Scope | Status |
|---|---|---|
| 1 | Skeleton, multi-tenant DbContext, first migration, CI | ✅ |
| 2 | Donors, products, donation intake → inventory lots | ✅ |
| 3 | Versioned policy sets, approval workflow, audit trail | ✅ |
| 4 | Rules engine, FEFO distributions, pickup slots | ✅ |
| — | Append-only inventory ledger for offline sync ([ADR 0002](docs/adr/0002-inventory-ledger.md)) | ✅ |
| 5 | Unit tests per rule, tenant isolation tests per endpoint | ✅ (the SaveChanges write guard is still open) |
| 6 | Impact report, observability, runbook | ✅ |
| — | Sign-in with roles, ARCO rights and offline sync | ✅ |
| — | Mobile app (`web/`) | ✅ (still to be compared with the Stitch designs) |
| — | Docker images and demo | ✅ |
| — | Hosting and pilot | Pending ([ADR 0003](docs/adr/0003-database.md) and [ADR 0004](docs/adr/0004-hosting.md)) |

## Documentation

- [Architecture guide (Spanish)](docs/arquitectura.md): layers, the path of one request, where to put new code.
- [Architecture decision records](docs/adr/).
- [Query tuning](docs/query-tuning.md) · [Runbook](docs/runbook.md).
- [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md) · [Code of conduct](CODE_OF_CONDUCT.md).

## How this project uses AI

Being honest about this matters for an open-source project that public institutions may audit.

- **Most of the code was written by an AI assistant (Claude Code)**, following the maintainer's
  instructions, in reviewable pull requests. Some sessions run unattended in the cloud; their decisions
  are logged in [docs/bitacora.md](docs/bitacora.md) and every change still goes through a pull request
  with green CI.
- **The maintainer decides.** Architecture choices are recorded as ADRs; the ones with real
  consequences (such as the database engine, ADR 0003) stay "Proposed" until the maintainer accepts them.
- **Rules for the AI** live in `CLAUDE.md`: no secrets or real personal data, no false legal claims about
  RapiJazz, tests with every behavior change, migrations with every schema change.
- **Some parts are deliberately written by hand.** `TODO(name):` tasks (with skipped tests waiting for
  them) are reserved for people, so the maintainers understand and can keep the code without AI.
- **AI can be wrong.** Tests, CI and human review are the safety net, not the AI's confidence. If you
  find a mistake, open an issue.

Contributors may use AI too, under the rules in [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[Apache License 2.0](LICENSE).

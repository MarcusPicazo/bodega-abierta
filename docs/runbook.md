# Runbook — Bodega Abierta API

How to deploy, migrate, back up and diagnose the API. Production hosting has not been chosen yet
([ADR 0004](adr/0004-hosting.md), Proposed); this runbook describes what the API needs from any host and what is already in the
repository. Update it when the hosting decision is made.

## 1. What the API needs

| Setting (environment variable) | What it is |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` on a server. `Development` and `Testing` enable the dev-only auth headers, so never use them on a server. |
| `ConnectionStrings__BodegaAbierta` | SQL Server connection string. Keep it in the host's secret store, never in the repository. |
| `Auth__Jwt__SigningKey` | **Required.** Secret of at least 32 bytes that signs access tokens. Generate one with `openssl rand -base64 48`. Changing it signs everybody out. The API refuses to start without it (except in Development, where it makes up a temporary one). |
| `Auth__Jwt__Issuer`, `Auth__Jwt__Audience`, `Auth__Jwt__AccessTokenMinutes` | Optional, defaults `bodega-abierta`, `bodega-abierta-api`, `15`. |
| `Auth__RefreshTokenDays` | Optional, default `14`: how long someone stays signed in without typing the password. |
| `Auth__BootstrapToken` | Empty by default. Set it **only** while creating the first Coordinator of a food bank (section 2a), then remove it. |
| `ImpactReport__KilogramsPerRation` | Optional, default `0.5`. Kilograms of food per equivalent ration. |
| `ImpactReport__Co2eKgPerKgFood` | Optional, default `2.5`. kg CO₂e avoided per kg of food rescued and not wasted. |
| `ImpactReport__MaxRangeDays` | Optional, default `731`. Longest period one report may cover. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Optional. Where to send traces and metrics (OTLP). Without it nothing is exported. |
| `OTEL_EXPORTER_OTLP_HEADERS`, `OTEL_EXPORTER_OTLP_PROTOCOL` | Optional, standard OpenTelemetry settings for the collector (API keys go here, as secrets). |
| `Serilog__MinimumLevel__Default` | Optional, default `Information`. |

The two impact factors are **estimates**. Whoever publishes the figures (for example to a donor) must
say which factors were used; the report returns them in `factors`.

## 2. Deploy

There are two images, and both run on any host that takes containers:

```bash
docker build -t bodega-abierta-api .         # listens on 8080
docker build -t bodega-abierta-web web       # listens on 3000, needs API_URL=http://<api>:8080
```

`docker-compose.demo.yml` runs the whole system on one machine with fictional data (see the README). It is
the reference for how the pieces connect, not a production setup.

- **Only the app is public**, behind something that terminates HTTPS (the session cookie requires it). The
  browser reaches the API through the app.
- **Keep the API on a private network** and set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` on it. The sign-in
  limit counts attempts per visitor address, which the app forwards. Never set it on an API that is reachable
  from the internet: anybody could then invent an address and avoid the limit.

Order of a deploy: back up, run `migrate` with the new API image (section 3), start the new API, then the new
app. After each deploy:

1. `GET /health/live` must answer 200 (the process is up).
2. `GET /health/ready` must answer 200 (it also checks the database).
3. Look at the logs for the first requests (see section 5).

### 2a. First Coordinator of a new food bank

Food banks are created with an operator command (there is no endpoint on purpose). Users are created by a
Coordinator (in the app: Más, Equipo y cuentas), so the very first one is bootstrapped:

0. Create the food bank and note the id it prints:
   ```bash
   docker run --rm -e ConnectionStrings__BodegaAbierta -e Auth__Jwt__SigningKey \
     bodega-abierta-api create-food-bank "Banco de Alimentos ..."
   ```
1. Set `Auth__BootstrapToken` to a long random value (`openssl rand -base64 32`) and restart the API.
2. Call, from a trusted machine:
   ```bash
   curl -X POST https://<host>/api/v1/auth/bootstrap \
     -H "Content-Type: application/json" -H "X-Bootstrap-Token: <the value>" \
     -d '{"foodBankId":"<id>","email":"<coordinator email>","displayName":"<name>","password":"<12+ characters>"}'
   ```
   It only works while that food bank has no users; afterwards it answers 422 `auth.bootstrap_not_allowed`.
3. **Remove `Auth__BootstrapToken`** and restart. With it empty, the endpoint always answers 403.
4. The Coordinator signs in with `POST /api/v1/auth/login` and creates the other users.

Roll back by redeploying the previous build. A rollback that crosses a migration also needs that
migration reverted (section 3), so prefer migrations that are backwards compatible.

## 3. Migrate the database

Migrations live in `src/BodegaAbierta.Infrastructure/Persistence/Migrations`. The API does **not**
migrate on startup: a migration is a deliberate step, run before the new build goes live.

Simplest: run the new API image once with the `migrate` command. It applies what is missing and exits.

```bash
docker run --rm -e ConnectionStrings__BodegaAbierta -e Auth__Jwt__SigningKey bodega-abierta-api migrate
```

To review the SQL first: generate an idempotent script, read it, run it.

```bash
dotnet ef migrations script --idempotent -p src/BodegaAbierta.Infrastructure -s src/BodegaAbierta.Api -o migrate.sql
sqlcmd -S <server> -d BodegaAbierta -U <user> -P <password> -C -i migrate.sql
```

Alternatively, a self-contained bundle that can run on a server without the SDK:

```bash
dotnet ef migrations bundle -p src/BodegaAbierta.Infrastructure -s src/BodegaAbierta.Api -o efbundle
./efbundle --connection "<connection string>"
```

Rules:

- **Back up before migrating** (section 4).
- The `InventoryLedger` migration converts existing lots into movements; it is safe to run once on a
  database that already has data, and records any mismatch as an `Adjustment` movement.
- To revert the latest migration in development: `dotnet ef database update <PreviousMigration> ...`.
  In production prefer a forward fix; the ledger is append-only and must never be edited by hand.

## 4. Back up and restore

The ledger is the inventory: losing the database means losing the stock history. Back up daily and
**test a restore** at least once a month.

Local Docker (container `bodega-abierta-sql`):

```bash
# Back up
docker exec bodega-abierta-sql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" \
  -Q "BACKUP DATABASE [BodegaAbierta] TO DISK = N'/var/opt/mssql/backup/BodegaAbierta.bak' WITH INIT, CHECKSUM, COMPRESSION"
docker cp bodega-abierta-sql:/var/opt/mssql/backup/BodegaAbierta.bak ./BodegaAbierta-$(date +%F).bak

# Restore test into a different database name, never over the live one
docker exec bodega-abierta-sql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" \
  -Q "RESTORE DATABASE [BodegaAbierta_RestoreTest] FROM DISK = N'/var/opt/mssql/backup/BodegaAbierta.bak'
      WITH MOVE 'BodegaAbierta' TO '/var/opt/mssql/data/BodegaAbierta_RestoreTest.mdf',
           MOVE 'BodegaAbierta_log' TO '/var/opt/mssql/data/BodegaAbierta_RestoreTest_log.ldf', CHECKSUM"
```

(`RESTORE FILELISTONLY FROM DISK = ...` shows the logical file names if they differ.) After a restore
test, check that `SELECT COUNT(*) FROM StockMovements` matches the source and that a few lots return
`isConsistent: true` from `GET /api/v1/inventory-lots/{id}/movements`. A managed database service
(Azure SQL, RDS...) provides automated backups; confirm the retention period and still run restore tests.

Backups contain personal data of donors and beneficiaries (LFPDPPP): store them encrypted, with access
limited to the people who operate the system, and delete them at the end of their retention period.

## 5. Diagnose

**Logs.** Serilog writes one JSON object per line to standard output outside Development (readable text
in Development). Each request produces one line: `HTTP GET /api/v1/... responded 200 in 12.3 ms`. The path
is logged without the query string, and EF Core never logs parameter values, so personal data does not
reach the logs; keep it that way when adding log lines (log ids, never names, phones or emails).
Change the level without redeploying code with `Serilog__MinimumLevel__Override__<Namespace>=Debug`.

**Traces and metrics.** With `OTEL_EXPORTER_OTLP_ENDPOINT` set, the API exports OpenTelemetry traces
(incoming HTTP requests, outgoing HTTP calls, the `ImpactReport` span) and metrics (HTTP server
duration, .NET runtime, `bodega.reports.impact`). Health checks are not traced. Any OTLP backend works
(Grafana Cloud, Honeycomb, Azure Monitor, a local Jaeger/Aspire dashboard).

**Common answers and what they mean:**

| Answer | Usual cause |
|---|---|
| 400 "Food bank not resolved" | The request did not say which food bank it is for. |
| 401 | No token, an expired or badly signed token, or wrong email/password at login. Access tokens last 15 minutes: the client must use `POST /api/v1/auth/refresh`. If everybody gets 401 after a deploy, check that `Auth__Jwt__SigningKey` did not change. |
| 403 | The user's role does not allow that endpoint, or `X-FoodBank-Id` names another food bank (`code: tenant.mismatch`). |
| 429 | Too many requests to `/api/v1/auth/*` from one address (20 per minute). |
| 404 on an id that exists | The id belongs to another food bank: tenant isolation working as designed. |
| 409 | A unique value already exists, or stock/slot changed concurrently: retry. |
| 412 / 428 | Stale or missing `If-Match`: GET the resource again. |
| 422 with `code` | A business rule; the `code` is stable (the PWA depends on it). |
| 500 | A bug. The log line has the exception; the trace id links it to the request. |

**Ledger checks.** `GET /api/v1/inventory-lots/{id}/movements` recomputes a lot's balance from its
movements; `isConsistent: false` means the cached `QuantityOnHand` disagrees with the ledger and needs a
look. A lot with a negative balance comes from two offline devices using the same stock: it is not an
error to delete, it needs a compensating `Adjustment` after a physical count.

**Database.** `GET /health` fails when SQL Server is unreachable. Check the connection string, that the
server accepts connections from the host, and the certificate setting (`TrustServerCertificate` is only
acceptable for local Docker).

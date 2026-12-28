# ADR 0004 — Where to host the API and the app

- **Status:** Proposed (to be decided by the maintainer)
- **Date:** 2026-12-28

## Context

The system is now three pieces: the .NET API, the app (`web/`, a small Node server) and the database. All
three run from containers (`Dockerfile`, `web/Dockerfile`), so they are not tied to a provider. RapiJazz is an
association in formation with no budget, the pilot is one food bank, and one part-time person operates it. So
the order of priorities is: monthly cost, how much there is to operate, and how easy it is to leave.

The database engine is a separate decision ([ADR 0003](0003-database.md), also Proposed) and changes the cost
of every option below. The API must not be public: only the app talks to it (see `docs/runbook.md`).

## Options

List prices in USD, before tax, checked on 2026-12-27 and 28. They change often: confirm them in each
provider's page before paying.

| Option | API + app | Database | About per month | For and against |
|---|---|---|---|---|
| **A. Railway, Hobby plan** | $5 minimum that includes $5 of use. Memory costs about $10 per GB-month and CPU about $20 per vCPU-month [1] | PostgreSQL from ADR 0003 (Neon) | **$5 to $10** | Private network between services, deploys from GitHub, nothing to patch. The bill varies with use, so set a spending limit. |
| **B. Render** | Two services with 512 MB at $7 each [2] | Its PostgreSQL from $6, or Neon | **$14 to $20** | Fixed bill, nothing to patch. |
| **C. One virtual server** | Hostinger KVM 1, 4 GB: $6.49 on a 24-month term, renews at $11.99 [3]. Hetzner CX23, 4 GB: €5.49 to €5.99 in Germany or Finland, shown as unavailable when checked [4][5] | On the same server: PostgreSQL, or SQL Server Express | **$7 to $12** | The only cheap option that also fits SQL Server. In exchange, updates, firewall, certificates and backups are our job, and one failure stops everything. |
| **D. Azure Container Apps** | Free each month: 180,000 vCPU-seconds, 360,000 GiB-seconds and 2 million requests [6] | Azure SQL free offer (ADR 0003) | **$0 plus overage** | Fits a later Microsoft nonprofit grant. The free amount is 200 hours of one container with a quarter of a vCPU, shared by two containers, so a warehouse open every day goes over it. The overage price could not be read on the page. |

The memory figure for option A is an estimate (about half a gigabyte for both services), not a measurement.

## Recommendation (proposed)

**Option A with PostgreSQL on Neon, if ADR 0003 is accepted.** It has the least to operate for one part-time
person, costs about $5 to $10 a month for the pilot, and leaving is easy because it is two containers and a
standard database.

If ADR 0003 is rejected and SQL Server stays, choose **D** when the nonprofit grant is approved, or **C** until
then, accepting the maintenance work.

## Not decided or done here

- Nothing has been deployed and no account was created: that costs money and is the maintainer's decision.
- The automatic deployment (staging on merge, production with approval) depends on the provider, so it is
  written when this ADR is accepted.
- Backups: Neon's restore window depends on the plan (ADR 0003). In option C, a daily backup outside the server
  has to be set up and a restore rehearsed before the pilot starts (runbook, section 4).

## Sources

1. Railway pricing: https://railway.com/pricing.md
2. Render pricing: https://render.com/pricing.md
3. Hostinger VPS: https://www.hostinger.com/vps-hosting.md
4. Hetzner price adjustment, June 2026: https://docs.hetzner.com/general/infrastructure-and-availability/price-adjustment/
5. Hetzner cost-optimized servers: https://www.hetzner.com/cloud/cost-optimized
6. Azure Container Apps pricing: https://azure.microsoft.com/en-us/pricing/details/container-apps/

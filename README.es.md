# Bodega Abierta — API central

[![CI](https://github.com/MarcusPicazo/bodega-abierta/actions/workflows/ci.yml/badge.svg)](https://github.com/MarcusPicazo/bodega-abierta/actions/workflows/ci.yml)
[![Licencia: Apache-2.0](https://img.shields.io/badge/licencia-Apache--2.0-blue.svg)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)

[English](README.md) · **Español**

API de código abierto (Apache-2.0) para administrar las bodegas de los bancos de alimentos en México.
Es un proyecto de RapiJazz (asociación civil en formación). La app que se usa en la bodega, que
funciona sin internet, está en [`web/`](web/README.md) y consume esta API.

> Estado: **Fase 6**. Reporte de impacto sobre el libro mayor de movimientos, logs estructurados
> (Serilog), trazas y métricas con OpenTelemetry, y un runbook de operación. Encima de las fases 1–5:
> multi-tenant, recepción de inventario, políticas con versiones y aprobación, auditoría, motor de reglas
> con entregas FEFO, y la batería de tests (por regla y de aislamiento entre bancos por endpoint).

## Qué resuelve

Muchos bancos de alimentos llevan su inventario en Excel o en papel. Así es difícil saber qué está
por caducar, cuánto se entregó a cada familia o cuánta comida se rescató en el mes. Bodega Abierta
registra cada donativo, entrega primero lo que caduca primero (FEFO), aplica las reglas de cada banco
y deja un historial auditable de todos los cambios.

## API (v1)

Toda llamada a `/api/v1/...` necesita un usuario con sesión (`Authorization: Bearer <access token>`) y el
encabezado `X-FoodBank-Id`, que debe ser el banco del propio usuario (otro banco recibe 403
`tenant.mismatch`).

| Recurso | Endpoints |
|---|---|
| `donors` (donantes) | `POST`, `GET` (paginado), `GET {id}`, `PUT {id}` (requiere `If-Match`) |
| `products` (productos) | `POST`, `GET` (paginado, `?category=`), `GET {id}`, `PUT {id}` (requiere `If-Match`) |
| `storage-locations` (ubicaciones) | `POST`, `GET` |
| `donation-intakes` (recepciones) | `POST` (crea un lote por línea, todo o nada), `GET {id}` |
| `inventory-lots` (lotes) | `GET` (orden FEFO; `?productId=&status=&expiringOnOrBefore=`), `GET {id}` |
| `policies` 🔒 (políticas) | `POST` (borrador, opcional `copyFromPolicySetId`), `GET`, `GET active`, `GET {id}`, `PUT {id}`, `POST {id}/submit`, `POST {id}/approve` 👑, `POST {id}/reject` 👑 |
| `audit-entries` 👑 (auditoría) | `GET` (`?entityType=&entityId=`) |
| `policies/evaluate` 🔒 | `POST` simulación → `{ allowed, policySetId, policySetVersion, violations[], allocation[] }` |
| `beneficiaries` (beneficiarios) | `POST`, `GET` (paginado), `GET {id}` |
| `pickup-slots` 🔒 (horarios) | `POST` (se valida contra `PickupWindow`), `GET` (`?from=&to=`), `GET {id}` |
| `distributions` 🔒 (entregas) | `POST` (asignación FEFO y reserva de horario; 422 con `violations`, 409 si el stock o el horario cambió al mismo tiempo), `GET {id}` |
| `inventory-lots/expiry-alerts` | `GET` lotes que caducan dentro de los días de la regla `ExpiryAlert` activa |
| `inventory-lots/{id}/movements` | `GET` el libro mayor del lote y el saldo recalculado a partir de él |
| `auth` 🌐 (sesión) | `POST login`, `POST refresh` (rota el refresh token), `POST logout`, `POST bootstrap` (primer coordinador de un banco) |
| `users` 👑 (usuarios) | `POST` (en el banco de quien llama), `GET` |
| `reports/impact` 🧾 (impacto) | `GET ?from=&to=` (fechas locales, inclusivas) → kg rescatados / entregados / mermados, % de merma, raciones equivalentes, CO₂e estimado |
| `donors/{id}`, `beneficiaries/{id}` 👑 (derechos ARCO) | `GET personal-data`, `POST anonymize` (requiere `If-Match`); ver [privacidad](docs/privacidad.md) |
| `sync/movements` 🔒 | `POST` movimientos capturados sin conexión → un resultado por movimiento; se puede reenviar |
| `inventory-lots/conflicts` 🔒 | `GET` lotes en negativo que hay que contar |
| `distributions` 🔒 (seguimiento) | `GET` (`?status=&from=&to=`), `POST {id}/pickup` |
| `food-bank` 🧾 | `GET` el nombre del banco de quien llama |
| `donor-portal` | `GET ?from=&to=` los donativos propios (solo `Donor`) |

### Autenticación y roles

`POST /api/v1/auth/login` con `{ "email", "password" }` regresa un access token JWT de 15 minutos y un
refresh token de un solo uso (se guarda solo su hash SHA-256; cada uso lo rota, y reusar uno viejo cierra
toda la sesión). El token lleva el id del usuario, su rol y su banco, y ningún dato personal.

| Rol | Puede |
|---|---|
| `Warehouse` (bodeguero) | todo lo marcado con 🔒: donantes, productos, recepciones, lotes, beneficiarios, horarios, entregas, redactar y enviar políticas, el reporte de impacto |
| `Coordinator` (coordinador / gerente) | todo lo del bodeguero y además 👑: aprobar o rechazar políticas, usuarios, auditoría, crear ubicaciones |
| `Donor` (donante) | solo 🧾: el reporte de impacto |

🌐 anónimo (con límite de intentos) · 🔒 `Warehouse` o `Coordinator` · 👑 solo `Coordinator` · 🧾 cualquier
rol. Un endpoint sin política igual exige sesión (política por defecto). Development y Testing también
aceptan los encabezados `X-User-Id` / `X-User-Roles` como atajo; en cualquier otro ambiente se ignoran.
El primer coordinador de un banco se crea con `POST /api/v1/auth/bootstrap` (ver el
[runbook](docs/runbook.md)).

### Motor de reglas

Cada tipo de regla es una estrategia (`IPolicyRuleEvaluator`) con parámetros JSON tipados, que se
validan al crear o editar una política:

| Regla | Parámetros (ejemplo) | Se aplica a |
|---|---|---|
| `FefoAllocation` | `{}` | entregas: un lote elegido a mano no puede saltarse otro que caduca antes |
| `ExpiryAlert` | `{"daysBeforeExpiry":3}` | entregas (solo aviso) y `expiry-alerts` |
| `PickupWindow` | `{"days":["Tuesday","Thursday"],"open":"09:00","close":"14:00","maxSlotCapacity":40}` | horarios y entregas |
| `BeneficiaryLimit` | `{"maxKg":25,"periodDays":7}` | entregas (solo productos en kg) |
| `DonorDropOffHours` | `{"days":["Monday","Friday"],"open":"08:00","close":"12:00"}` | recepciones |

Las horas son locales a `timeZone` (por defecto `America/Mexico_City`). Las validaciones básicas
(stock, cupo del horario, beneficiario inactivo, horario en el pasado) se aplican aunque no haya
política activa.

Una política pasa por Borrador → Pendiente → Activa → Retirada; si se rechaza, regresa de Pendiente a
Borrador. Quien la envía no puede aprobar su propia versión, y un índice único filtrado garantiza que
haya a lo más una versión activa por banco. Cada alta, cambio o baja queda en `AuditEntries` gracias a
un `SaveChangesInterceptor` de EF Core (valores antes y después en JSON, quién y cuándo), dentro de la
misma transacción.

Los errores siguen RFC 9457 (ProblemDetails): 400 validación, 404 no encontrado, 409 duplicado,
412 `If-Match` desactualizado, 422 regla de negocio (con un `code`, por ejemplo `lot.expiry_required`),
428 falta `If-Match`.

### Reporte de impacto

`GET /api/v1/reports/impact?from=2026-01-01&to=2026-12-31` es una sola consulta agregada sobre
`StockMovements` (plan e índice en [docs/query-tuning.md](docs/query-tuning.md)). Los kilos solo cuentan
productos que se miden en kilos; los que se cuentan por pieza salen aparte en `units*`. Las raciones y el
CO₂e son **estimaciones** con dos factores configurables (`ImpactReport:KilogramsPerRation`, 0.5 kg por
defecto; `ImpactReport:Co2eKgPerKgFood`, 2.5 por defecto), y la respuesta siempre dice qué factores usó.

## Observabilidad

- **Logs:** Serilog, un objeto JSON por línea fuera de Development y texto legible en Development. Los
  niveles salen de la sección `Serilog` de la configuración.
- **Trazas y métricas:** OpenTelemetry (ASP.NET Core, HttpClient, runtime de .NET y la fuente/medidor
  propios `BodegaAbierta`). Con `OTEL_EXPORTER_OTLP_ENDPOINT` se exportan a cualquier backend OTLP.
- **Los datos personales no salen:** el log de peticiones omite la query string, EF Core nunca registra
  los valores de los parámetros y la instrumentación HTTP de OpenTelemetry oculta los valores de la query
  (LFPDPPP).
- **Operación:** desplegar, migrar, respaldar, restaurar y diagnosticar en [docs/runbook.md](docs/runbook.md).

## Probarlo todo con datos ficticios

Solo con Docker (base de datos, API y app):

```bash
cp .env.example .env            # luego elige los valores
docker compose -f docker-compose.demo.yml up --build
```

Abre http://localhost:3000 y entra como `coordinacion@example.org`, `bodega@example.org` o
`donante@example.org`, con la `DEMO_PASSWORD` que elegiste.

## Correrlo en tu computadora

Necesitas el SDK de .NET 10, Docker y `dotnet-ef` (`dotnet tool install -g dotnet-ef`).

```bash
cp .env.example .env            # luego pon una contraseña fuerte en MSSQL_SA_PASSWORD
docker compose up -d            # SQL Server en localhost:1434 (contenedor: bodega-abierta-sql)

dotnet user-secrets set "ConnectionStrings:BodegaAbierta" \
  "Server=localhost,1434;Database=BodegaAbierta;User Id=sa;Password=<tu contraseña>;TrustServerCertificate=True" \
  --project src/BodegaAbierta.Api

dotnet ef database update -p src/BodegaAbierta.Infrastructure -s src/BodegaAbierta.Api
dotnet run --project src/BodegaAbierta.Api --launch-profile http
curl http://localhost:5194/health
```

## Tests

```bash
dotnet test   # los tests de integración levantan su propio SQL Server con Testcontainers
```

## Multi-tenant

Cada entidad que pertenece a un banco implementa `ITenantOwned`. `BodegaAbiertaDbContext` les agrega a
todas un filtro global (`Tenant`) sobre `FoodBankId`. El banco sale del encabezado `X-FoodBank-Id` y, si
hay sesión, debe coincidir con el `food_bank_id` del token; sin banco, las consultas no regresan nada. Ver `docs/adr/0001-dotnet-backend.md`.

El filtro solo protege las lecturas. Todavía falta el guardián de escrituras en `SaveChangesAsync`
(ver el test marcado como `Skip` en `TenantIsolationTests`).

## Hoja de ruta

| Fase | Alcance | Estado |
|---|---|---|
| 1 | Esqueleto, DbContext multi-tenant, primera migración, CI | ✅ |
| 2 | Donantes, productos, recepción → lotes de inventario | ✅ |
| 3 | Políticas con versiones, aprobación y auditoría | ✅ |
| 4 | Motor de reglas, entregas FEFO, horarios de recolección | ✅ |
| — | Libro mayor de inventario para sincronizar offline ([ADR 0002](docs/adr/0002-inventory-ledger.md)) | ✅ |
| 5 | Tests por regla y de aislamiento entre bancos por endpoint | ✅ (falta el guardián de escrituras en SaveChanges) |
| 6 | Reporte de impacto, observabilidad, runbook | ✅ |
| — | Sesiones con roles, derechos ARCO y sincronización sin conexión | ✅ |
| — | App para celular (`web/`) | ✅ (falta comparar con los diseños de Stitch) |
| — | Imágenes Docker y demo | ✅ |
| — | Hosting y piloto | Pendiente ([ADR 0003](docs/adr/0003-database.md) y [ADR 0004](docs/adr/0004-hosting.md)) |

## Documentación

- [Guía de arquitectura](docs/arquitectura.md): las capas, el recorrido de una petición y dónde va el código nuevo.
- [Registros de decisiones (ADR)](docs/adr/).
- [Afinación de consultas](docs/query-tuning.md) · [Runbook](docs/runbook.md) · [Bitácora](docs/bitacora.md).
- [Cómo contribuir](CONTRIBUTING.md) · [Seguridad](SECURITY.md) · [Código de conducta](CODE_OF_CONDUCT.md).

## Cómo usamos IA

Ser honestos con esto importa en un proyecto abierto que instituciones públicas podrían auditar.

- **La mayor parte del código la escribió un asistente de IA (Claude Code)**, con instrucciones de quien
  mantiene el proyecto, en pull requests revisables. Algunas sesiones trabajan solas en la nube; sus
  decisiones quedan en [docs/bitacora.md](docs/bitacora.md) y todo cambio pasa por un pull request con
  el CI en verde.
- **Decide una persona.** Las decisiones de arquitectura quedan en ADR; las que tienen consecuencias
  reales (como el motor de base de datos, ADR 0003) se quedan en "Proposed" hasta que el mantenedor las acepta.
- **Las reglas para la IA** están en `CLAUDE.md`: nada de secretos ni datos personales reales, nada de
  afirmaciones legales falsas sobre RapiJazz, tests con cada cambio de comportamiento y migración con
  cada cambio de esquema.
- **Algunas partes se escriben a mano a propósito.** Las tareas `TODO(nombre):` (con tests omitidos que
  las esperan) son para personas, para que quien mantenga el proyecto entienda el código y pueda
  seguirlo sin IA.
- **La IA se equivoca.** La red de seguridad son los tests, el CI y la revisión humana, no la seguridad
  con la que responde la IA. Si encuentras un error, abre un issue.

Si contribuyes, también puedes usar IA, con las reglas de [CONTRIBUTING.md](CONTRIBUTING.md).

## Licencia

[Apache License 2.0](LICENSE).

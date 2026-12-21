# Bitácora de sesiones automáticas

Registro de lo que hacen las sesiones de Claude Code que trabajan solas en la nube (tarea programada
«Bodega Abierta: backend en segundo plano»): qué se hizo, en qué PR, cuántas pruebas pasan y qué
decisiones se tomaron sin poder preguntar. Lo más reciente va arriba.

## 2026-12-21 — ADR 0003: PostgreSQL o SQL Server (PR #6)

**Qué se hizo:** `docs/adr/0003-database.md` en estado **Proposed**. Compara costos reales de hosting
(Azure SQL Database con su oferta gratuita, SQL Server Express en una VM, Neon, Supabase, Azure Database
for PostgreSQL, DigitalOcean), lista cada pieza del código atada a SQL Server (rowversion → xmin, UTC en
`timestamptz`, check constraints, índice filtrado, intercalación sin distinción de mayúsculas, código de
error de duplicados, migraciones, Testcontainers) y los riesgos. **No se cambió código**: la decisión es
de Marcus. Se enlazó desde el ADR 0002 y `CLAUDE.md`.

**Pruebas:** sin cambios de comportamiento; el CI corre la misma batería (unitarias 171 pasan / 16
omitidas; integración 58 / 4).

**Decisiones tomadas sin preguntar**

- *Recomendación propuesta:* PostgreSQL antes del piloto, porque hoy no hay datos en producción (cambiar
  ahora es barato), la base es el único costo fijo mensual y hay más opciones baratas (de $0 a ~$5 USD al
  mes para el piloto), sin licencias para ningún banco o institución. También se dejan escritas las
  razones para quedarse en SQL Server (beca de Microsoft para ONG y todo en Azure).
- *Precios:* precios de lista en USD consultados el 21 dic 2026, con fuentes. La página de precios de
  Azure SQL no mostró cifras; se citó la oferta gratuita oficial y un reporte de usuario, y se pide
  confirmar en la calculadora.
- *Beca de Azure ($2,000):* se menciona, pero el ADR dice que RapiJazz todavía no está constituida y no
  debe contar con ella por ahora.
- *Riesgo señalado:* el paso a UTC toca el `TODO(Marcus)` de fechas locales de recolección; con
  PostgreSQL ese TODO se volvería obligatorio.

## 2026-12-21 — Fase 6: reporte de impacto, observabilidad y runbook (PR #5)

**Qué se hizo**

- `GET /api/v1/reports/impact?from=&to=`: kg rescatados, kg entregados, kg mermados, % de merma,
  raciones equivalentes y CO₂e estimado, más piezas rescatadas/entregadas/mermadas de productos que se
  cuentan por unidad. Es **una sola consulta** `GROUP BY (unidad, tipo)` sobre `StockMovements`
  (`ImpactReportService`); las fórmulas están en `ImpactCalculator`, que se prueba sin base de datos.
- Migración `ImpactReportIndex`: el índice `IX_StockMovements_FoodBankId_Type_OccurredAt` ahora también
  incluye `InventoryLotId`, para que el join con los lotes no necesite *key lookups*.
- `docs/query-tuning.md` (consulta, índice, plan esperado y cómo verificarlo), `docs/runbook.md`
  (desplegar, migrar, respaldar, restaurar, diagnosticar).
- Serilog (JSON en servidores, texto en Development) y OpenTelemetry (trazas y métricas de ASP.NET Core,
  HttpClient, runtime y la fuente/medidor `BodegaAbierta`; exporta por OTLP si existe
  `OTEL_EXPORTER_OTLP_ENDPOINT`).
- README en inglés y español al día, con una sección honesta sobre el uso de IA. `CLAUDE.md` y
  `docs/arquitectura.md` al día (fases 1–6 hechas; el ADR 0002 ya estaba "Accepted").

**Pruebas (CI de GitHub Actions):** unitarias 171 pasan, 16 omitidas (eran 157/15); integración 58
pasan, 4 omitidas (eran 51/4). Las omitidas son los `TODO(Marcus)`.

**Decisiones tomadas sin preguntar**

- *Fechas locales.* `from` y `to` son fechas inclusivas en `America/Mexico_City` (la misma zona por
  defecto del motor de reglas), convertidas a `[from 00:00, to+1 00:00)`. El banco todavía no guarda su
  propia zona horaria.
- *Kilos vs. piezas.* Solo los productos en kg cuentan para kilos, merma, raciones y CO₂e; las piezas van
  aparte porque el catálogo no sabe cuánto pesa una pieza. No inventé un peso por pieza.
- *Definiciones.* Entregado = asignaciones − devoluciones (`Release`). Merma % = mermado / rescatado del
  mismo periodo (puede pasar de 100 % si se tira comida recibida antes). CO₂e = (rescatado − mermado) ×
  factor, nunca negativo. Los ajustes (`Adjustment`) y traspasos no cuentan.
- *Factores por defecto, configurables:* 0.5 kg por ración y 2.5 kg CO₂e por kg de comida. Son
  estimaciones de partida, **no** cifras oficiales; la respuesta siempre devuelve los factores usados.
  Conviene que Marcus los revise con el banco piloto antes de publicar números.
- *Periodo máximo:* 731 días (configurable), para que nadie lance una consulta sobre toda la historia.
- *Sin autorización todavía:* el endpoint sigue el patrón actual (solo pide banco). Los roles llegan en la
  tarea C (JWT).
- *Paquetes:* OpenTelemetry 1.12 tiene avisos de seguridad (NU1902, que el repo trata como error); se usan
  OpenTelemetry 1.21.0 / instrumentaciones 1.21.0 y 1.20.1, y Serilog.AspNetCore 10.0.0.
- *Entorno:* esta sesión en la nube no tiene acceso a `api.nuget.org`, así que no pudo compilar ni correr
  pruebas localmente. El CI de GitHub Actions fue el compilador y el que corrió todas las pruebas; la
  migración se escribió a mano (Designer y snapshot incluidos) y el CI la aplicó sobre SQL Server real.
- *TODO nuevo para Marcus:* desglose del reporte por categoría de producto (`ImpactCalculator`, con su
  prueba omitida en `ImpactCalculatorTests`).

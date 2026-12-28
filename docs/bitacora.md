# Bitácora de sesiones automáticas

Registro de lo que hacen las sesiones de Claude Code que trabajan solas en la nube (tarea programada
«Bodega Abierta: backend en segundo plano»): qué se hizo, en qué PR, cuántas pruebas pasan y qué
decisiones se tomaron sin poder preguntar. Lo más reciente va arriba.

## 2026-12-28 — Preparar el despliegue

**Qué se hizo:** imágenes Docker de la API y de la app; `docker-compose.demo.yml`, que levanta todo en una
computadora con datos ficticios; comandos de operación en la misma API (`migrate`, `create-food-bank`,
`seed-demo`); `/health/ready`; y el [ADR 0004](adr/0004-hosting.md) con opciones de hosting, en "Proposed".

**Prueba completa en el CI:** un trabajo nuevo (`full-stack`) construye las imágenes, levanta SQL Server, la API
y la app, y un navegador recorre recepción, merma sin conexión, entrega, conteo, entrega programada, datos
personales y portal del donante.

**Decisiones tomadas sin preguntar**

- *No se desplegó nada ni se creó ninguna cuenta:* cuesta dinero y lo decide Marcus.
- *El despliegue automático queda pendiente:* depende del proveedor que se elija en el ADR 0004.
- *Crear un banco es un comando y no un endpoint:* así nadie puede hacerlo desde internet.
- *Los datos de la demo son ficticios* y usan correos `@example.org`.

## 2026-12-28 — App para celular (PWA) en `web/`

**Qué se hizo:** la app con Next.js, TypeScript y Tailwind. Pantallas: entrar, inicio, recibir donativo,
inventario por urgencia, detalle de lote (entregar, merma, conteo), entregas, comprobante interno, panel de
impacto con CSV, reglas y su aprobación, datos personales (ARCO), equipo y cuentas, y portal del donante.
Se instala en el celular y funciona sin conexión: lo capturado se guarda primero en el celular y se sube solo.

**Pruebas:** unitarias (Vitest) de fechas, cantidades, CSV y la cola sin conexión, y pruebas en un navegador
tamaño celular (Playwright) contra una API simulada, incluida una merma capturada sin red.

**Decisiones tomadas sin preguntar**

- *En `web/` y no en otro repo:* `CLAUDE.md` decía repo aparte, pero el prompt 8 pide `/web`. Un solo repo deja
  cambiar la API y la app en el mismo PR.
- *Sin las pantallas de Stitch:* siguen en el disco E: de Marcus. Se usó la marca (morado #6741D9, Inter) con un
  diseño propio. Cuando se suban a `design/` hay que compararlas.
- *Tipos escritos a mano:* el prompt pedía generarlos del OpenAPI, pero esta sesión no puede correr la API.
- *Sin selector de banco:* cada cuenta pertenece a un solo banco.
- *El refresh token va en una cookie `httpOnly`* que la página no puede leer.
- *Programar una entrega sí pide conexión*, porque aparta lotes. Entregar en la puerta no la pide.
- *Un lote caducado no se puede entregar desde la app*, solo registrar como merma.
- *Al salir se borra la copia local* de donantes y beneficiarios, pero no lo que falte por subir.
- *Pendiente:* crear y editar reglas desde la app; hoy solo se ven, se aprueban o se rechazan.

## 2026-12-28 — API que necesita la app: entregas, recolección y portal del donante

**Qué se hizo:** `GET /api/v1/distributions` (lista con filtros), `POST /api/v1/distributions/{id}/pickup`
(confirmar que recogieron), `GET /api/v1/food-bank` (nombre del banco) y `GET /api/v1/donor-portal` (los
donativos propios de un donante y su impacto estimado). Una cuenta `Donor` se puede ligar a un donante con
`donorId` al crearla (migración `UserAccountDonor`).

**Decisiones tomadas sin preguntar**

- *El donante sale siempre de la cuenta, nunca de la petición:* así nadie puede pedir los donativos de otro.
- *Confirmar dos veces no falla:* en la bodega dos personas pueden tocar el mismo botón.
- *Anonimizar a un donante también cierra y anonimiza sus cuentas del portal.*
- *Raciones y CO₂e del portal* se calculan sobre los kilos donados, con los mismos factores del reporte.
- *Pendiente:* ligar una cuenta `Donor` que ya existe; hoy solo se puede al crearla.

## 2026-12-28 — Sincronización sin conexión, lado de la API

**Qué se hizo:** `POST /api/v1/sync/movements` recibe hasta 200 movimientos (merma, entrega directa y ajuste
por conteo) y contesta uno por uno: `Applied`, `Duplicate` o `Rejected` con un código. Reenviar un lote no
duplica nada. `POST /api/v1/donation-intakes` acepta un `id` generado en el celular, para que un reintento no
reciba dos veces la misma comida. `GET /api/v1/inventory-lots/conflicts` lista los lotes en negativo.

**Decisiones tomadas sin preguntar**

- *Un movimiento malo no detiene a los demás:* la respuesta es 200 con el detalle por movimiento.
- *Dos celulares sobre el mismo lote:* la API reintenta hasta 5 veces con datos frescos en vez de actualizar el
  saldo con SQL directo, como sugería el ADR 0002. Así las reglas del lote siguen viviendo solo en el dominio.
- *Entrega sin conexión:* es un movimiento `Allocation` ligado al beneficiario. No revisa las reglas de la
  política (por ejemplo, kilos por periodo) porque la comida ya salió; tampoco crea una `Distribution`.
- *El ajuste es solo para `Coordinator`:* es la forma de resolver un lote en conflicto.
- *Merma y estado del lote:* un lote que llega a cero por merma queda `Distributed` y no `Discarded`; eso es
  parte del `TODO(Marcus)` de `RecordWaste`, que no se tocó.

## 2026-12-28 — Privacidad: derechos ARCO y `docs/privacidad.md`

**Qué se hizo:** `GET /api/v1/donors/{id}/personal-data` y `/beneficiaries/{id}/personal-data` (acceso), y
`POST .../anonymize` en los dos (cancelación), solo para `Coordinator`. Anonimizar borra nombre, correo,
teléfono y las notas de los donativos, y también tacha esos datos en la auditoría, todo en una transacción.
Los kilos y las fechas se conservan, así el inventario y el reporte de impacto siguen cuadrando.
`docs/privacidad.md` explica qué datos personales hay, dónde están y cómo atender una solicitud.

**Decisiones tomadas sin preguntar**

- *Anonimizar en vez de borrar la fila:* un donante tiene donativos y un beneficiario entregas; borrarlos
  rompería el libro de inventario, que no se edita.
- *La auditoría se tacha, no se borra:* se conserva quién cambió qué registro y cuándo, sin los valores.
- *Un beneficiario con una recolección futura no se puede anonimizar todavía* (422
  `privacy.pending_distribution`): la bodega necesita saber quién va a llegar.
- *Sin migración:* no se agregó una columna "anonimizado el"; la fecha está en la auditoría.
- *Pendiente:* los datos del personal (cuentas de usuario) todavía no tienen estos endpoints. El enmascarado
  de la auditoría y el guardián de escrituras siguen siendo `TODO(Marcus)`.

## 2026-12-21 — Autenticación JWT con roles y autorización por endpoint (PR #7)

**Qué se hizo**

- `POST /api/v1/auth/login | refresh | logout | bootstrap` y `GET/POST /api/v1/users`. Access token JWT de
  15 minutos (HMAC-SHA256) con `sub`, `role` y `food_bank_id`, sin datos personales. Refresh token aleatorio
  de 256 bits, guardado solo como hash SHA-256, de un solo uso: cada refresh lo rota y reusar uno ya rotado
  revoca toda la sesión (familia). Contraseñas con el `PasswordHasher` de ASP.NET Core (PBKDF2 con sal).
- Roles `Warehouse` (bodeguero), `Coordinator` (coordinador/gerente) y `Donor` (donante); políticas
  `Staff`, `Coordinator` e `ImpactReaders` en **cada** controller, y una política por defecto que exige
  sesión (si alguien olvida `[Authorize]`, el endpoint queda cerrado, no abierto).
- Aislamiento por banco: `TenantClaimGuardMiddleware` responde 403 `tenant.mismatch` si el encabezado
  `X-FoodBank-Id` no es el banco del token, antes de llegar al controller. Los usuarios se crean siempre en
  el banco de quien llama, nunca en uno que venga en el body.
- Tablas `UserAccounts` y `RefreshTokens` (migración `UserAccounts`, escrita a mano con Designer y
  snapshot; el CI la aplicó en SQL Server real). Ninguna de las dos se copia a la auditoría.
- Límite de 20 peticiones por minuto por IP en `/api/v1/auth/*`.
- README (EN/ES), runbook (llave de firma, primer coordinador, diagnóstico de 401/403/429),
  `CLAUDE.md` y `docs/arquitectura.md` al día.

**Pruebas (CI):** unitarias 192 pasan, 16 omitidas (eran 171/16); integración 75 pasan, 4 omitidas (eran
58/4). Nuevas: matriz de autorización por rol con JWT reales, rotación y robo de refresh token, logout,
bootstrap, correo duplicado entre bancos (409), token de un banco con encabezado de otro (403), que
usuarios y tokens no lleguen a la auditoría, y unitarias del dominio, el emisor de JWT, el hasher, el
guard y los validadores.

**Decisiones tomadas sin preguntar**

- *Implementación propia simple, no ASP.NET Core Identity completo:* solo hacían falta usuarios con un rol
  y un banco; Identity agrega ~7 tablas y conceptos (claims, logins externos, tokens de usuario) que no se
  usan. Sí se reutiliza su `PasswordHasher`.
- *Tres roles, como pide la tarea programada.* El prompt 7 del doc menciona también `Admin`; no se agregó:
  `Coordinator` es el gerente y administra usuarios de su banco. Un administrador de toda la plataforma
  puede venir después.
- *Un usuario = un banco y un rol; el correo es único entre bancos* (el login busca por correo antes de
  saber el banco).
- *Primer coordinador:* endpoint `bootstrap` protegido por un secreto temporal (`Auth:BootstrapToken`) que
  solo funciona si el banco no tiene usuarios; documentado en el runbook.
- *`TODO(Marcus)` de `HttpTenantContext` (que el claim gane al encabezado):* **no se implementó.** Se
  reescribió para que siga teniendo sentido: hoy el middleware ya rechaza un encabezado distinto al claim,
  y lo que falta (su TODO) es que el claim *resuelva* el banco para que el cliente ya no tenga que mandar
  el encabezado. Mientras tanto la PWA debe mandar `X-FoodBank-Id` igual al de su token.
- *Pendiente del prompt 7, fuera del alcance de esta tarea:* el guardián de escrituras en `SaveChanges` y el
  enmascarado de correo/teléfono de donantes en la auditoría son `TODO(Marcus)` y no se tocaron; los
  endpoints ARCO (exportar/anonimizar datos de una persona) y `docs/privacidad.md` quedan para otra tarea.
- *Donante:* por ahora solo lee el reporte de impacto del banco (agregado, sin datos personales). Su
  historial propio necesita ligar el usuario con su `Donor` y llega con el portal del donante (prompt 10).
- *Paquetes:* `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.15, y se fijó `Microsoft.Bcl.Cryptography`
  10.0.16 porque la versión transitiva tenía un aviso de seguridad alto (NU1903).
- *Pruebas existentes:* el cliente por defecto de las pruebas ahora es un usuario de desarrollo con roles
  `Warehouse` y `Coordinator`, y `CreateClientAs` sin roles es un bodeguero. Se ajustaron tres pruebas que
  usaban un cliente anónimo para probar "falta el banco" (ahora sería 401 antes que 400).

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

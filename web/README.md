# Bodega Abierta: app

La app que usa la gente de la bodega, en el celular. Se instala desde el navegador y funciona sin internet.
Next.js, TypeScript y Tailwind. Habla con la API de .NET de este mismo repo.

## Correrla en tu computadora

Sin SQL Server ni .NET, con datos ficticios:

```bash
npm install
npm run mock                                # API simulada en http://localhost:5080
npm run dev                                 # en otra terminal: http://localhost:3000
```

Entra con `bodega@example.org`, `coordinacion@example.org` o `donante@example.org` y cualquier contraseña.

Con la API real: `API_URL=http://localhost:<puerto> npm run dev`. El navegador nunca habla directo con la API;
pasa por este servidor (`app/api`).

## Cómo funciona sin conexión

1. **Abrir la app.** `app/sw.js/route.ts` guarda las pantallas en el celular. Por eso todas son estáticas y el id
   viaja en la dirección (`/inventario/lote?id=...`). Una pantalla nueva se agrega a `lib/routes.ts`.
2. **Ver datos.** `useLoad` (`lib/hooks.ts`) muestra la última copia guardada y luego pregunta al servidor.
3. **Capturar.** Donativos, entregas directas, mermas y conteos pasan por `lib/outbox.ts`: primero se guardan en
   el celular y después se suben. Cada uno lleva un id generado ahí mismo, y con él la API reconoce un reintento
   y no lo cuenta dos veces.
4. **Si algo se rechaza** (por ejemplo, el lote ya no existe), queda en Más, Por subir, con el motivo.

El modo sin conexión solo se activa en la versión compilada (`npm run build && npm start`), no en `npm run dev`.

## Pruebas

```bash
npm run lint && npm run typecheck
npm test                                    # fechas, cantidades, cola sin conexión
npx playwright install chromium             # una sola vez
npm run build && npm run e2e                # navegador tamaño celular, contra la API simulada
```

La API simulada sigue los contratos de la real pero no todas sus reglas. Si cambias un contrato de la API,
actualiza `lib/types.ts` y `mock/server.mjs`.

## Textos

En español, para quien está cargando cajas: frases cortas y verbos claros. La app nunca dice que RapiJazz sea
donataria autorizada ni que un comprobante sea deducible.

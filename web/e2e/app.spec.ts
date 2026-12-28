import { expect, test, type Page } from "@playwright/test";

async function signIn(page: Page, who: "bodega" | "coordinacion" | "donante") {
  await page.goto("/entrar");
  await page.getByLabel("Correo").fill(`${who}@example.org`);
  await page.getByLabel("Contraseña").fill("una-contraseña-de-prueba");
  await page.getByRole("button", { name: "Entrar" }).click();
}

async function pick(page: Page, field: string, option: string) {
  await page.getByRole("button", { name: new RegExp(`^${field}:`) }).click();
  await page.getByRole("dialog", { name: field }).getByRole("button", { name: option }).click();
}

test("a wrong password is explained", async ({ page }) => {
  await page.goto("/");
  await expect(page).toHaveURL(/\/entrar$/);
  await page.getByLabel("Correo").fill("bodega@example.org");
  await page.getByLabel("Contraseña").fill("mala");
  await page.getByRole("button", { name: "Entrar" }).click();
  await expect(page.getByRole("alert").filter({ hasText: "no coinciden" })).toBeVisible();
});

test("the refresh token never reaches the page and the session survives a reload", async ({ page, context }) => {
  const answer = page.waitForResponse("**/api/session/login");
  await signIn(page, "bodega");
  expect(await (await answer).json()).not.toHaveProperty("refreshToken");
  const cookie = (await context.cookies()).find((c) => c.name === "ba_refresh");
  expect(cookie).toMatchObject({ httpOnly: true, sameSite: "Strict", secure: true });
  await expect(page.getByRole("heading", { name: "Sacar primero" })).toBeVisible();
  await page.reload();
  await expect(page.getByRole("heading", { name: "Banco de Alimentos Demo" })).toBeVisible();
});

test("warehouse staff receive a donation and see it in stock", async ({ page }) => {
  await signIn(page, "bodega");
  await page.getByRole("link", { name: "Recibir", exact: true }).click();
  await pick(page, "Quién dona", "Mercado Las Flores");
  await page.getByRole("button", { name: "Agregar producto" }).click();
  await pick(page, "Producto", "Pollo entero");
  await page.getByLabel("Cantidad").fill("12,5");
  await page.getByRole("button", { name: "Agregar al donativo" }).click();
  await expect(page.getByRole("alert").filter({ hasText: "falta la fecha" })).toBeVisible();
  await page.getByRole("button", { name: "3 días" }).click();
  await page.getByRole("button", { name: "Agregar al donativo" }).click();
  await page.getByRole("button", { name: "Recibir donativo" }).click();
  await expect(page.getByText("12.5 kg de Mercado Las Flores. Ya está en el inventario.")).toBeVisible();
  await page.getByRole("link", { name: "Ver inventario" }).click();
  await expect(page.getByRole("link", { name: /Pollo entero.*12.5 kg/ })).toBeVisible();
});

test("without a connection the app opens, saves waste and uploads it once when it is back", async ({ page, context }) => {
  await signIn(page, "bodega");
  await expect(page.getByRole("heading", { name: "Sacar primero" })).toBeVisible();
  await page.evaluate(() => navigator.serviceWorker.ready.then(() => undefined));
  await page.getByRole("link", { name: "Inventario", exact: true }).click();
  await expect(page.getByRole("link", { name: /Arroz/ })).toBeVisible();

  await context.setOffline(true);
  await page.reload();
  await page.getByRole("link", { name: /Arroz.*80.25 kg/ }).click();
  await expect(page.getByRole("heading", { name: "Arroz" })).toBeVisible();
  await page.getByRole("button", { name: "Registrar merma" }).click();
  await page.getByLabel("Cuánto sale").fill("5");
  await page.getByLabel("Empaque roto").check();
  await page.getByRole("dialog").getByRole("button", { name: "Registrar merma" }).click();
  await expect(page.getByText("Guardado en este celular")).toBeVisible();
  await expect(page.getByText("75.25 kg").first()).toBeVisible();
  await expect(page.getByRole("status").filter({ hasText: "Sin conexión: 1 por subir" })).toBeVisible();

  await context.setOffline(false);
  await expect(page.getByRole("status").filter({ hasText: "por subir" })).toBeHidden();
  await expect(page.getByText("Empaque roto")).toBeVisible();
  await expect(page.getByText("75.25 kg").first()).toBeVisible();
});

test("expired food can be thrown away but not handed over", async ({ page }) => {
  await signIn(page, "bodega");
  await page.getByRole("link", { name: /Caducó ayer/ }).first().click();
  await expect(page.getByText("Ya caducó: no se entrega")).toBeVisible();
  await expect(page.getByRole("button", { name: "Entregar", exact: true })).toBeHidden();
  await expect(page.getByRole("button", { name: "Registrar merma" })).toBeEnabled();
});

test("a delivery is planned by expiry, scheduled and confirmed", async ({ page }) => {
  await signIn(page, "bodega");
  await page.getByRole("link", { name: "Entregas", exact: true }).click();
  await page.getByRole("link", { name: "Programar entrega" }).click();
  await pick(page, "Quién recibe", "Familia López");
  await page.getByRole("button", { name: /^Cuándo recogen/ }).click();
  await page.getByRole("dialog").getByRole("button", { name: /Quedan 8/ }).click();
  await page.getByRole("button", { name: "Agregar producto" }).click();
  await pick(page, "Producto", "Frijol negro");
  await page.getByLabel("Cantidad").fill("9999");
  await page.getByRole("button", { name: "Agregar a la entrega" }).click();
  await page.getByRole("button", { name: "Revisar lotes" }).click();
  await expect(page.getByText("Frijol negro: No hay suficiente existencia")).toBeVisible();

  await page.getByRole("button", { name: "Quitar Frijol negro" }).click();
  await page.getByRole("button", { name: "Agregar producto" }).click();
  await pick(page, "Producto", "Frijol negro");
  await page.getByLabel("Cantidad").fill("4");
  await page.getByRole("button", { name: "Agregar a la entrega" }).click();
  await page.getByRole("button", { name: "Revisar lotes" }).click();
  await page.getByRole("button", { name: "Programar entrega" }).click();
  await expect(page.getByText("No es un recibo deducible")).toBeVisible();
  await page.getByRole("button", { name: "Confirmar que recogieron" }).click();
  await expect(page.getByText("Entregada")).toBeVisible();
});

test("coordination sees the impact, approves rules and can remove personal data", async ({ page }) => {
  await signIn(page, "coordinacion");
  await page.getByRole("link", { name: "Más", exact: true }).click();
  await page.getByRole("link", { name: "Panel e impacto" }).click();
  await expect(page.getByText("Rescatados")).toBeVisible();
  const file = page.waitForEvent("download");
  await page.getByRole("button", { name: /Descargar para Excel/ }).click();
  expect((await file).suggestedFilename()).toMatch(/^impacto-.*\.csv$/);

  await page.goto("/reglas");
  await expect(page.getByText("hasta 25 kg cada 14 días")).toBeVisible();
  await page.getByRole("button", { name: "Aprobar" }).click();
  await expect(page.getByText("Versión 2, aprobada")).toBeVisible();

  await page.goto("/personas");
  await page.getByRole("button", { name: "Huerta San Isidro" }).click();
  await expect(page.getByRole("button", { name: "Borrar sus datos" })).toBeDisabled();
  await page.getByLabel("Para confirmar").fill("BORRAR");
  await page.getByRole("button", { name: "Borrar sus datos" }).click();
  await expect(page.getByText("Se borraron sus datos personales")).toBeVisible();
  await expect(page.getByRole("button", { name: /Donante anonimizado/ })).toBeVisible();
});

test("a donor only sees their own donations", async ({ page }) => {
  await signIn(page, "donante");
  await expect(page).toHaveURL(/\/donante$/);
  await expect(page.getByText("Panadería La Espiga, esto donaste")).toBeVisible();
  await page.goto("/inventario");
  await expect(page).toHaveURL(/\/donante$/);
});

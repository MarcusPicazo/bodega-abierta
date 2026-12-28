import { expect, test, type Page } from "@playwright/test";

// The real thing: this app, the .NET API and SQL Server, started by docker-compose.demo.yml with its demo data.
const password = process.env.DEMO_PASSWORD!;

async function signIn(page: Page, who: string) {
  await page.goto("/entrar");
  await page.getByLabel("Correo").fill(`${who}@example.org`);
  await page.getByLabel("Contraseña").fill(password);
  await page.getByRole("button", { name: "Entrar" }).click();
}

async function pick(page: Page, field: string, option: string) {
  await page.getByRole("button", { name: new RegExp(`^${field}:`) }).click();
  await page.getByRole("dialog", { name: field }).getByRole("button", { name: option }).click();
}

test("receive, throw away offline, deliver and report, against the real API", async ({ page, context }) => {
  test.setTimeout(120_000);
  await signIn(page, "coordinacion");
  await expect(page.getByRole("heading", { name: "Banco de Alimentos Demo" })).toBeVisible();
  await expect(page.getByRole("link", { name: /Jitomate saladet.*35 kg/ })).toBeVisible();

  // A donation.
  await page.getByRole("link", { name: "Recibir", exact: true }).click();
  await pick(page, "Quién dona", "Mercado Las Flores");
  await page.getByRole("button", { name: "Agregar producto" }).click();
  await pick(page, "Producto", "Jitomate saladet");
  await page.getByLabel("Cantidad").fill("8.25");
  // Expires today: also proves that the reception day is Mexico City's, whatever the UTC date is.
  await page.getByRole("button", { name: "Hoy", exact: true }).click();
  await page.getByRole("button", { name: "Agregar al donativo" }).click();
  await page.getByRole("button", { name: "Recibir donativo" }).click();
  await expect(page.getByText("Ya está en el inventario.")).toBeVisible();

  // Waste recorded without a connection reaches the ledger once.
  await page.getByRole("link", { name: "Ver inventario" }).click();
  await page.evaluate(() => navigator.serviceWorker.ready.then(() => undefined));
  await page.getByRole("link", { name: /Jitomate saladet.*8.25 kg/ }).click();
  await expect(page.getByText("Recepción")).toBeVisible();
  await context.setOffline(true);
  await page.getByRole("button", { name: "Registrar merma" }).click();
  await page.getByLabel("Cuánto sale").fill("1.25");
  await page.getByLabel("Se echó a perder").check();
  await page.getByRole("dialog").getByRole("button", { name: "Registrar merma" }).click();
  await expect(page.getByText("Guardado en este celular")).toBeVisible();
  await context.setOffline(false);
  await expect(page.getByText("−1.25 kg")).toBeVisible();
  await expect(page.getByText("7 kg", { exact: true })).toBeVisible();

  // A delivery on the spot and a physical count.
  await page.getByRole("button", { name: "Entregar", exact: true }).click();
  await page.getByLabel("Cuánto sale").fill("2");
  await pick(page, "Quién recibe", "Familia López");
  await page.getByRole("dialog").getByRole("button", { name: "Entregar", exact: true }).click();
  await expect(page.getByText("Entrega registrada.")).toBeVisible();
  await page.getByRole("button", { name: "Registrar conteo" }).click();
  await page.getByLabel("Cuánto hay en realidad").fill("4.5");
  await page.getByRole("dialog").getByRole("button", { name: "Registrar conteo" }).click();
  await expect(page.getByText("Conteo físico: hay 4.5 kg")).toBeVisible();

  // A scheduled delivery: planned by expiry, then handed over.
  await page.getByRole("link", { name: "Entregas", exact: true }).click();
  await page.getByRole("link", { name: "Programar entrega" }).click();
  await pick(page, "Quién recibe", "Familia López");
  await page.getByRole("button", { name: /^Cuándo recogen/ }).click();
  await page.getByRole("dialog").getByRole("button", { name: /Quedan 9/ }).click();
  await page.getByRole("button", { name: "Agregar producto" }).click();
  await pick(page, "Producto", "Arroz");
  await page.getByLabel("Cantidad").fill("3.5");
  await page.getByRole("button", { name: "Agregar a la entrega" }).click();
  await page.getByRole("button", { name: "Revisar lotes" }).click();
  await page.getByRole("button", { name: "Programar entrega" }).click();
  await page.getByRole("button", { name: "Confirmar que recogieron" }).click();
  await expect(page.getByText("Entregada")).toBeVisible();

  // Screens only coordination has.
  await page.goto("/panel");
  await expect(page.getByText("raciones")).toBeVisible();
  await page.goto("/reglas");
  await expect(page.getByText("hasta 60 kg cada 14 días")).toBeVisible();
  await page.goto("/equipo");
  await expect(page.getByText("bodega@example.org")).toBeVisible();
  await page.goto("/personas");
  await page.getByRole("button", { name: "Panadería La Espiga" }).click();
  await page.getByLabel("Para confirmar").fill("BORRAR");
  await page.getByRole("button", { name: "Borrar sus datos" }).click();
  await expect(page.getByText("Se borraron sus datos personales")).toBeVisible();

  // The session outlives a reload: the refresh cookie works against the real API.
  await page.reload();
  await expect(page.getByRole("heading", { name: "Datos personales" })).toBeVisible();
  await page.getByRole("navigation").getByRole("link", { name: "Más", exact: true }).click();
  await page.getByRole("button", { name: "Salir" }).click();
  await expect(page).toHaveURL(/\/entrar$/);
});

test("the donor's portal shows what the linked donor gave", async ({ page }) => {
  await signIn(page, "donante");
  await expect(page.getByText("Huerta San Isidro, esto donaste a Banco de Alimentos Demo")).toBeVisible();
  // The demo donations are at most 12 days old, but "this year" may have just started.
  await page.getByRole("button", { name: "30 días" }).click();
  await expect(page.getByText("275.3 kg")).toBeVisible();
  await expect(page.getByText("Frijol negro")).toBeVisible();
});

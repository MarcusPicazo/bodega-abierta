// A stand-in for the .NET API, in memory, with fictional data: lets you work on the screens and run the
// browser tests without SQL Server. It follows the API's contracts and codes, not all of its rules; the real
// check is the full-stack job in CI. Users: bodega@, coordinacion@ and donante@example.org, any password.
import { createServer } from "node:http";
import { randomUUID as uuid } from "node:crypto";

const BANK = "0190a000-0000-7000-8000-000000000001";
const MX = "America/Mexico_City";
const day = (offset) => new Intl.DateTimeFormat("en-CA", { timeZone: MX }).format(new Date(Date.now() + offset * 86_400_000));
const at = (offset, time) => new Date(`${day(offset)}T${time}:00-06:00`).toISOString();
const round = (n) => Math.round(n * 1000) / 1000;

const donors = [
  ["Panadería La Espiga", "Business"], ["Mercado Las Flores", "Business"], ["Huerta San Isidro", "NonProfit"],
].map(([name, type]) => ({ id: uuid(), name, type, email: null, phone: null, isActive: true, version: "AAAB" }));
const products = [
  ["Frijol negro", "Grains", "Kilogram", false], ["Leche entera 1 L", "Dairy", "Unit", true], ["Jitomate saladet", "FruitsAndVegetables", "Kilogram", true],
  ["Pan de caja", "Bakery", "Unit", true], ["Atún en lata", "Canned", "Unit", true], ["Arroz", "Grains", "Kilogram", false], ["Pollo entero", "MeatAndFish", "Kilogram", true],
].map(([name, category, unit, isPerishable]) => ({ id: uuid(), name, category, unit, isPerishable, version: "AAAB" }));
const locations = [["A-01", "Anaquel seco", "Dry"], ["R-01", "Cámara fría", "Refrigerated"], ["C-01", "Congelador", "Frozen"]].map(([code, name, storageType]) => ({ id: uuid(), code, name, storageType }));
const beneficiaries = [["Comedor El Buen Día", "Organization"], ["Familia López", "Household"], ["Casa Hogar Girasol", "Organization"]].map(([name, type]) => ({ id: uuid(), name, type, phone: null, isActive: true, version: "AAAB" }));
const users = [["bodega", "Ana Robles", "Warehouse"], ["coordinacion", "Teresa Mora", "Coordinator"], ["donante", "Contacto La Espiga", "Donor"]].map(([mail, displayName, role]) => ({
  id: uuid(), foodBankId: BANK, email: `${mail}@example.org`, displayName, role, isActive: true, createdAt: at(-40, "09:00"), lastLoginAt: null, donorId: role === "Donor" ? donors[0].id : null,
}));

const lots = [];
const movements = [];
const intakes = [];
const slots = [];
const distributions = [];

function addMovement(lot, type, quantity, occurredAt, extra = {}) {
  movements.push({ id: uuid(), inventoryLotId: lot.id, type, quantity, actor: "ana", occurredAt, clientMovementId: uuid(), sourceId: null, reason: null, ...extra });
  lot.quantityOnHand = round(lot.quantityOnHand + quantity);
  lot.status = lot.quantityOnHand > 0 ? "Available" : "Distributed";
}

function receive({ id = uuid(), donorId, receivedAt = new Date().toISOString(), notes = null, lines }) {
  const known = intakes.find((i) => i.id === id);
  if (known) return known;
  const created = lines.map((line) => {
    const product = products.find((p) => p.id === line.productId);
    const lot = { id: uuid(), productId: product.id, donationIntakeId: id, storageLocationId: line.storageLocationId, initialQuantity: line.quantity, quantityOnHand: 0, unit: product.unit, expiresOn: line.expiresOn, status: "Available", receivedAt, version: "AAAB" };
    lots.push(lot);
    addMovement(lot, "Intake", line.quantity, receivedAt);
    return lot;
  });
  const intake = { id, donorId, receivedAt, notes, lots: created };
  intakes.push(intake);
  return intake;
}

const seed = (donor, product, location, quantity, expires, ago) =>
  receive({ donorId: donors[donor].id, receivedAt: at(-ago, "11:20"), lines: [{ productId: products[product].id, storageLocationId: locations[location].id, quantity, expiresOn: expires === null ? null : day(expires) }] });
if (process.env.MOCK_EMPTY !== "1") {
  seed(1, 2, 1, 38.5, 0, 3); seed(0, 3, 0, 46, 1, 1); seed(1, 1, 1, 72, 4, 2); seed(1, 6, 2, 25.4, 6, 5);
  seed(2, 0, 0, 180, null, 12); seed(1, 4, 0, 240, 410, 20); seed(2, 5, 0, 95.25, null, 9); seed(0, 3, 0, 30, -1, 6);
  addMovement(lots[4], "Allocation", -42, at(-4, "10:15")); addMovement(lots[0], "Waste", -3.5, at(-1, "13:05"), { reason: "Se echó a perder" });
  slots.push({ id: uuid(), startsAt: at(0, "23:30"), endsAt: at(0, "23:59"), capacity: 8, reservedCount: 1, version: "AAAB" }, { id: uuid(), startsAt: at(1, "10:00"), endsAt: at(1, "12:00"), capacity: 10, reservedCount: 2, version: "AAAB" });
  for (const [slot, who, product, quantity] of [[0, 0, 0, 20], [1, 1, 0, 6], [1, 2, 5, 15]]) {
    const lot = lots.find((l) => l.productId === products[product].id);
    distributions.push({ id: uuid(), beneficiaryId: beneficiaries[who].id, pickupSlotId: slots[slot].id, scheduledFor: slots[slot].startsAt, status: "Scheduled", policySetId: null, createdBy: "ana", createdAt: at(-1, "12:00"), allocations: [{ inventoryLotId: lot.id, productId: lot.productId, unit: lot.unit, quantity }], warnings: [] });
    addMovement(lot, "Allocation", -quantity, at(-1, "12:00"));
  }
}
const rules = [
  { id: uuid(), type: "FefoAllocation", parameters: {} }, { id: uuid(), type: "ExpiryAlert", parameters: { daysBeforeExpiry: 3 } },
  { id: uuid(), type: "PickupWindow", parameters: { days: ["Tuesday", "Thursday", "Saturday"], open: "09:00", close: "14:00", maxSlotCapacity: 20 } },
];
const policy = (version, status, extra) => ({ id: uuid(), version, description: null, status, createdBy: users[0].id, submittedBy: users[0].id, submittedAt: at(-2, "16:40"), approvedAt: null, rejectionReason: null, rules, rowVersion: "AAAB", ...extra });
const policies = [
  policy(2, "PendingApproval", { description: "Ponemos un límite por familia para que alcance.", rules: [...rules, { id: uuid(), type: "BeneficiaryLimit", parameters: { maxKg: 25, periodDays: 14 } }] }),
  policy(1, "Active", { approvedAt: at(-30, "10:00") }),
];

const sessions = new Map(); // refresh token -> user id
const problem = (status, extra = {}) => ({ status, body: { status, title: "Problem", ...extra } });
const ok = (body, status = 200) => ({ status, body });
const page = (items, query) => {
  const number = Number(query.get("page") ?? 1);
  const size = Number(query.get("pageSize") ?? 20);
  return ok({ items: items.slice((number - 1) * size, number * size), page: number, pageSize: size, totalCount: items.length });
};
const tokens = (user) => {
  const refreshToken = uuid();
  sessions.set(refreshToken, user.id);
  const later = (minutes) => new Date(Date.now() + minutes * 60_000).toISOString();
  return ok({ accessToken: user.id, accessTokenExpiresAt: later(15), refreshToken, refreshTokenExpiresAt: later(20_000), user });
};
const fefo = (list) => [...list].sort((a, b) => (a.expiresOn ?? "9999").localeCompare(b.expiresOn ?? "9999"));
const add = (list, body, extra) => {
  const row = { id: uuid(), ...body, ...extra };
  list.push(row);
  return ok(row, 201);
};

function plan(body) {
  const allocation = [];
  const violations = [];
  body.lines.forEach((line, lineIndex) => {
    let left = line.quantity;
    for (const lot of fefo(lots.filter((l) => l.productId === line.productId && l.quantityOnHand > 0 && (!l.expiresOn || l.expiresOn >= day(0))))) {
      if (left <= 0) break;
      const quantity = Math.min(left, lot.quantityOnHand);
      allocation.push({ lineIndex, productId: line.productId, inventoryLotId: lot.id, quantity, expiresOn: lot.expiresOn });
      left = round(left - quantity);
    }
    if (left > 0) violations.push({ ruleType: null, code: "inventory.insufficient", severity: "Error", message: "Not enough", lineIndex });
  });
  return { allowed: violations.length === 0, policySetId: null, policySetVersion: 1, violations, allocation };
}

function sync(body, user) {
  const results = body.movements.map((m) => {
    const lot = lots.find((l) => l.id === m.inventoryLotId);
    const base = { clientMovementId: m.clientMovementId, inventoryLotId: m.inventoryLotId, code: null, message: null };
    if (movements.some((x) => x.clientMovementId === m.clientMovementId)) return { ...base, outcome: "Duplicate", quantityOnHand: lot?.quantityOnHand ?? null };
    const code = !lot ? "sync.lot_not_found"
      : m.type === "Waste" && !m.reason ? "movement.reason_required"
      : m.type === "Allocation" && !beneficiaries.some((b) => b.id === m.beneficiaryId) ? "sync.beneficiary_not_found"
      : m.type === "Adjustment" && user.role !== "Coordinator" ? "sync.adjustment_needs_coordinator" : null;
    if (code) return { ...base, outcome: "Rejected", code, message: code, quantityOnHand: null };
    addMovement(lot, m.type, m.type === "Adjustment" ? m.quantity : -m.quantity, m.occurredAt, { clientMovementId: m.clientMovementId, reason: m.reason, sourceId: m.beneficiaryId });
    return { ...base, outcome: "Applied", quantityOnHand: lot.quantityOnHand };
  });
  return ok({ results, lotsInConflict: lots.filter((l) => l.quantityOnHand < 0).map((l) => l.id) });
}

const factors = { kilogramsPerRation: 0.5, co2eKgPerKgFood: 2.5 };
function impact(query) {
  const [from, to] = [query.get("from"), query.get("to")];
  const total = (type, unit) => Math.abs(movements.reduce((sum, m) => {
    const lot = lots.find((l) => l.id === m.inventoryLotId);
    const date = new Intl.DateTimeFormat("en-CA", { timeZone: MX }).format(new Date(m.occurredAt));
    return m.type === type && lot.unit === unit && date >= from && date <= to ? sum + m.quantity : sum;
  }, 0));
  const [rescued, distributed, wasted] = ["Intake", "Allocation", "Waste"].map((t) => round(total(t, "Kilogram")));
  return ok({
    from, to, timeZone: MX, kilogramsRescued: rescued, kilogramsDistributed: distributed, kilogramsWasted: wasted, wastePercent: rescued ? Math.round((wasted / rescued) * 10_000) / 100 : null,
    unitsRescued: total("Intake", "Unit"), unitsDistributed: total("Allocation", "Unit"), unitsWasted: total("Waste", "Unit"),
    rationsEquivalent: Math.floor(distributed / 0.5), co2eAvoidedKg: Math.round((rescued - wasted) * 25) / 10, factors,
  });
}
function portal(query, user) {
  const mine = intakes.filter((i) => i.donorId === user.donorId).sort((a, b) => b.receivedAt.localeCompare(a.receivedAt));
  const all = mine.flatMap((i) => i.lots);
  const sum = (unit) => all.filter((l) => l.unit === unit).reduce((s, l) => s + l.initialQuantity, 0);
  return ok({
    donorName: donors.find((d) => d.id === user.donorId).name, from: query.get("from"), to: query.get("to"), kilogramsDonated: sum("Kilogram"), unitsDonated: sum("Unit"),
    rationsEquivalent: Math.floor(sum("Kilogram") / 0.5), co2eAvoidedKg: sum("Kilogram") * 2.5, factors,
    donations: mine.map((i) => ({ id: i.id, receivedAt: i.receivedAt, lines: i.lots.map((l) => ({ productName: products.find((p) => p.id === l.productId).name, quantity: l.initialQuantity, unit: l.unit })) })),
  });
}

function route(method, path, query, body, headers) {
  const key = `${method} ${path}`;
  if (key === "POST auth/login") {
    const user = users.find((u) => u.email === body.email?.toLowerCase() && u.isActive);
    return user && body.password !== "mala" ? tokens(user) : problem(401);
  }
  if (key === "POST auth/refresh" || key === "POST auth/logout") {
    const user = users.find((u) => u.id === sessions.get(body.refreshToken));
    sessions.delete(body.refreshToken);
    return path.endsWith("logout") ? { status: 204 } : user ? tokens(user) : problem(401);
  }

  const user = users.find((u) => headers.authorization === `Bearer ${u.id}`);
  if (!user) return problem(401);
  if (headers["x-foodbank-id"] !== BANK) return problem(403, { code: "tenant.mismatch" });
  const coordinator = user.role === "Coordinator";

  switch (key) {
    case "GET food-bank": return ok({ id: BANK, name: "Banco de Alimentos Demo" });
    case "GET reports/impact": return impact(query);
    case "GET donor-portal": return user.role === "Donor" ? portal(query, user) : problem(403);
  }
  if (user.role === "Donor") return problem(403);

  switch (key) {
    case "GET donors": return page([...donors].sort((a, b) => a.name.localeCompare(b.name)), query);
    case "POST donors": return add(donors, body, { isActive: true, version: "AAAB" });
    case "GET products": return page([...products].sort((a, b) => a.name.localeCompare(b.name)), query);
    case "POST products": return add(products, body, { version: "AAAB" });
    case "GET beneficiaries": return page([...beneficiaries].sort((a, b) => a.name.localeCompare(b.name)), query);
    case "POST beneficiaries": return add(beneficiaries, body, { isActive: true, version: "AAAB" });
    case "GET storage-locations": return ok(locations);
    case "POST storage-locations": return coordinator ? add(locations, body) : problem(403);
    case "GET pickup-slots": return ok(slots.filter((s) => s.startsAt >= new Date(query.get("from") ?? 0).toISOString()));
    case "POST pickup-slots": return add(slots, { ...body, startsAt: new Date(body.startsAt).toISOString(), endsAt: new Date(body.endsAt).toISOString() }, { reservedCount: 0, version: "AAAB" });
    case "GET inventory-lots": return page(fefo(lots.filter((l) => !query.get("status") || l.status === query.get("status"))), query);
    case "GET inventory-lots/conflicts": return ok(lots.filter((l) => l.quantityOnHand < 0));
    case "POST donation-intakes": return ok(receive(body), 201);
    case "POST sync/movements": return sync(body, user);
    case "GET policies": return ok(policies);
    case "POST policies/evaluate": return ok(plan(body));
    case "GET users": return coordinator ? ok(users) : problem(403);
    case "POST users": return coordinator ? add(users, { ...body, password: undefined }, { foodBankId: BANK, isActive: true, createdAt: new Date().toISOString(), lastLoginAt: null }) : problem(403);
    case "GET distributions": {
      const list = distributions
        .filter((d) => (!query.get("status") || d.status === query.get("status")) && (!query.get("from") || d.scheduledFor >= new Date(query.get("from")).toISOString()) && (!query.get("to") || d.scheduledFor < new Date(query.get("to")).toISOString()))
        .sort((a, b) => a.scheduledFor.localeCompare(b.scheduledFor))
        .map((d) => ({ ...d, beneficiaryName: beneficiaries.find((b) => b.id === d.beneficiaryId).name }));
      return page(list, query);
    }
    case "POST distributions": {
      const evaluation = plan(body);
      if (!evaluation.allowed) return problem(422, { code: "policy.violation", violations: evaluation.violations });
      const slot = slots.find((s) => s.id === body.pickupSlotId);
      slot.reservedCount++;
      const now = new Date().toISOString();
      const allocations = evaluation.allocation.map((a) => {
        const lot = lots.find((l) => l.id === a.inventoryLotId);
        addMovement(lot, "Allocation", -a.quantity, now);
        return { inventoryLotId: lot.id, productId: lot.productId, unit: lot.unit, quantity: a.quantity };
      });
      return add(distributions, { beneficiaryId: body.beneficiaryId, pickupSlotId: slot.id, scheduledFor: slot.startsAt, status: "Scheduled", policySetId: null, createdBy: user.id, createdAt: now, allocations, warnings: [] });
    }
  }

  const [collection, id, action] = path.split("/");
  if (collection === "inventory-lots") {
    const lot = lots.find((l) => l.id === id);
    if (!lot) return problem(404);
    if (action !== "movements") return ok(lot);
    return ok({ inventoryLotId: id, unit: lot.unit, ledgerBalance: lot.quantityOnHand, isConsistent: true, movements: movements.filter((m) => m.inventoryLotId === id).sort((a, b) => a.occurredAt.localeCompare(b.occurredAt)) });
  }
  if (collection === "distributions") {
    const distribution = distributions.find((d) => d.id === id);
    if (!distribution) return problem(404);
    if (action === "pickup") distribution.status = "PickedUp";
    return ok(distribution);
  }
  if (collection === "policies" && coordinator) {
    const found = policies.find((p) => p.id === id);
    if (action === "approve") {
      policies.filter((p) => p.status === "Active").forEach((p) => (p.status = "Retired"));
      Object.assign(found, { status: "Active", approvedAt: new Date().toISOString() });
    } else Object.assign(found, { status: "Draft", rejectionReason: body.reason });
    return ok(found);
  }
  if ((collection === "donors" || collection === "beneficiaries") && coordinator) {
    const person = (collection === "donors" ? donors : beneficiaries).find((p) => p.id === id);
    if (!person) return problem(404);
    if (action === "personal-data") return ok({ ...person, generatedAt: new Date().toISOString() });
    if (action === "anonymize") return ok(Object.assign(person, { name: collection === "donors" ? "Donante anonimizado" : "Beneficiario anonimizado", email: null, phone: null, isActive: false }));
  }
  return problem(404);
}

const port = Number(process.env.PORT ?? 5080);
createServer(async (request, response) => {
  const url = new URL(request.url, "http://mock");
  let text = "";
  for await (const chunk of request) text += chunk;
  const result = route(request.method, url.pathname.replace("/api/v1/", ""), url.searchParams, text ? JSON.parse(text) : {}, request.headers);
  response.writeHead(result.status, { "Content-Type": "application/json" });
  response.end(result.body === undefined ? undefined : JSON.stringify(result.body));
}).listen(port, () => console.log(`Mock API on http://localhost:${port}`));

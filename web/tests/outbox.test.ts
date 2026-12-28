import "fake-indexeddb/auto";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError, OfflineError } from "@/lib/errors";

const api = vi.fn();
let user: { id: string; foodBankId: string } | null;
vi.mock("@/lib/api", () => ({ api: (...args: unknown[]) => api(...args) }));
vi.mock("@/lib/session", () => ({ getUser: () => user }));

const { db } = await import("@/lib/db");
const { discard, flush, listOutbox, myOutbox, pendingDelta, retry, submit } = await import("@/lib/outbox");

const waste = (id: string, quantity = 2) => ({
  id, kind: "movement" as const, label: `Merma ${id}`,
  payload: { clientMovementId: id, inventoryLotId: "lot-1", type: "Waste" as const, quantity, occurredAt: "2026-12-28T10:00:00-06:00", beneficiaryId: null, reason: "Caducó" },
});
const intake = (id: string) => ({
  id, kind: "intake" as const, label: `Donativo ${id}`,
  payload: { id, donorId: "d", receivedBy: "Ana", receivedAt: "2026-12-28T10:00:00-06:00", notes: null, lines: [] },
});
const applied = (path: string, options: { body: { movements: { clientMovementId: string }[] } }) =>
  path === "sync/movements"
    ? { results: options.body.movements.map((m) => ({ clientMovementId: m.clientMovementId, outcome: "Applied" })), lotsInConflict: [] }
    : {};

beforeEach(async () => {
  user = { id: "ana", foodBankId: "bank" };
  api.mockReset();
  await (await db()).clear("outbox");
});

describe("outbox", () => {
  it("sends right away when there is a connection", async () => {
    api.mockImplementation(async (p, o) => applied(p, o));
    expect(await submit(waste("m1"))).toEqual({ status: "synced" });
    expect(await listOutbox()).toEqual([]);
  });

  it("keeps the capture without a connection and sends the same id later", async () => {
    api.mockRejectedValue(new OfflineError());
    expect(await submit(waste("m1"))).toEqual({ status: "queued" });
    expect(await submit(intake("i1"))).toEqual({ status: "queued" });

    api.mockReset();
    api.mockImplementation(async (p, o) => applied(p, o));
    await flush();

    expect(api.mock.calls.map(([path]) => path)).toEqual(["donation-intakes", "sync/movements"]);
    expect(api.mock.calls[0]![1].body.id).toBe("i1");
    expect(api.mock.calls[1]![1].body.movements[0].clientMovementId).toBe("m1");
    expect(await listOutbox()).toEqual([]);
  });

  it("a rejected capture goes back to the form instead of staying in the list", async () => {
    api.mockResolvedValue({ results: [{ clientMovementId: "m1", outcome: "Rejected", code: "sync.lot_not_found" }], lotsInConflict: [] });
    expect(await submit(waste("m1"))).toEqual({ status: "failed", message: "Ese lote ya no existe." });
    expect(await listOutbox()).toEqual([]);
  });

  it("one rejected movement does not hold the others and can be retried or discarded", async () => {
    api.mockRejectedValue(new OfflineError());
    await submit(waste("m1"));
    await submit(waste("m2"));
    api.mockResolvedValue({ results: [
      { clientMovementId: "m1", outcome: "Rejected", code: "sync.lot_not_found" }, { clientMovementId: "m2", outcome: "Duplicate" },
    ], lotsInConflict: [] });
    await flush();

    expect(await listOutbox()).toMatchObject([{ id: "m1", state: "failed", error: "Ese lote ya no existe." }]);
    api.mockResolvedValue({ results: [{ clientMovementId: "m1", outcome: "Applied" }], lotsInConflict: [] });
    await retry("m1");
    expect(await listOutbox()).toEqual([]);
    await discard("nope");
  });

  it("a server error or an expired session never loses the capture", async () => {
    for (const status of [401, 409, 429, 500]) {
      api.mockRejectedValue(new ApiError(status, {}));
      expect(await submit(intake(`i${status}`))).toEqual({ status: "queued" });
    }
    expect(await listOutbox()).toHaveLength(4);
  });

  it("an invalid intake does not block the movements behind it", async () => {
    api.mockRejectedValue(new OfflineError());
    await submit(intake("i1"));
    await submit(waste("m1"));
    api.mockImplementation(async (p, o) => {
      if (p === "donation-intakes") throw new ApiError(422, { code: "donor.inactive" });
      return applied(p, o);
    });
    await flush();
    expect(await listOutbox()).toMatchObject([{ id: "i1", state: "failed", error: "Ese donante está inactivo." }]);
  });

  it("never sends what another person captured on the same phone", async () => {
    api.mockRejectedValue(new OfflineError());
    await submit(waste("m1"));
    user = { id: "luis", foodBankId: "bank" };
    api.mockReset();
    await flush();
    expect(api).not.toHaveBeenCalled();
    expect(await myOutbox()).toEqual([]);
    expect(await listOutbox()).toHaveLength(1);
  });

  it("sends 200 movements per request", async () => {
    api.mockRejectedValue(new OfflineError());
    const database = await db();
    for (let i = 0; i < 205; i++) {
      await database.put("outbox", { ...waste(`m${i}`), userId: "ana", foodBankId: "bank", createdAt: i, state: "pending" });
    }
    api.mockImplementation(async (p, o) => applied(p, o));
    await flush();
    expect(api.mock.calls.map(([, o]) => o.body.movements.length)).toEqual([200, 5]);
    expect(await listOutbox()).toEqual([]);
  });

  it("knows how much of a lot is already gone on this phone", async () => {
    api.mockRejectedValue(new OfflineError());
    await submit(waste("m1", 2));
    await submit(waste("m2", 0.5));
    expect(pendingDelta(await myOutbox(), "lot-1")).toBe(-2.5);
    expect(pendingDelta(await myOutbox(), "lot-2")).toBe(0);
  });
});

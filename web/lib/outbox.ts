import { api } from "./api";
import { db, type OutboxItem } from "./db";
import { ApiError, codeMessage, errorMessage } from "./errors";
import { getUser } from "./session";
import type { MovementPayload, SyncResponse } from "./types";

/**
 * Everything the warehouse captures goes through here, online or not: first it is written to this device,
 * then it is sent. If the connection drops at any point, the same ids are sent again and the API recognizes
 * them, so nothing is lost and nothing is counted twice.
 */
export const OUTBOX_EVENT = "ba:outbox";
const BATCH = 200;

export type SubmitResult = { status: "synced" | "queued" } | { status: "failed"; message: string };

/** Omit that keeps the union: `kind` still decides the type of `payload`. */
type New<T> = T extends unknown ? Omit<T, "userId" | "foodBankId" | "createdAt" | "state" | "error"> : never;

function changed() {
  if (typeof window !== "undefined") window.dispatchEvent(new Event(OUTBOX_EVENT));
}

export async function listOutbox(): Promise<OutboxItem[]> {
  return (await db()).getAllFromIndex("outbox", "createdAt");
}

/** Only the signed-in person's items: whoever captured something is who the ledger will name. */
export async function myOutbox(): Promise<OutboxItem[]> {
  const user = getUser();
  return user ? (await listOutbox()).filter((i) => i.userId === user.id && i.foodBankId === user.foodBankId) : [];
}

export async function discard(id: string): Promise<void> {
  await (await db()).delete("outbox", id);
  changed();
}

export async function retry(id: string): Promise<void> {
  const database = await db();
  const item = await database.get("outbox", id);
  if (item) {
    await database.put("outbox", { ...item, state: "pending", error: undefined });
    changed();
    await flush();
  }
}

/** Saves on the device and tries to send right away. */
export async function submit(item: New<OutboxItem>): Promise<SubmitResult> {
  const user = getUser();
  if (!user) return { status: "failed", message: "Tu sesión terminó. Vuelve a entrar." };

  const database = await db();
  const stored = { ...item, userId: user.id, foodBankId: user.foodBankId, createdAt: Date.now(), state: "pending" } as OutboxItem;
  await database.put("outbox", stored);
  changed();
  await flush();

  const after = await database.get("outbox", item.id);
  if (!after) return { status: "synced" };
  if (after.state === "failed") {
    // The person is still looking at the form: let them fix it there instead of leaving it in the list.
    await discard(item.id);
    return { status: "failed", message: after.error ?? "No se pudo guardar." };
  }
  return { status: "queued" };
}

let running: Promise<void> | null = null;

/** Sends everything pending, oldest first. Safe to call at any time and from several tabs. */
export function flush(): Promise<void> {
  // A call that arrives during a run waits for it and then runs again, so an item saved meanwhile is not left behind.
  const previous = running;
  const next = (async () => {
    await previous;
    if (typeof navigator !== "undefined" && navigator.locks) await navigator.locks.request("ba-outbox", run);
    else await run();
  })().finally(() => {
    if (running === next) running = null;
    changed();
  });
  running = next;
  return next;
}

async function run(): Promise<void> {
  const database = await db();
  const pending = (await myOutbox()).filter((i) => i.state === "pending");

  const fail = (item: OutboxItem, error: string) => database.put("outbox", { ...item, state: "failed", error });

  try {
    for (const item of pending) {
      if (item.kind !== "intake") continue;
      try {
        await api("donation-intakes", { method: "POST", body: item.payload });
        await database.delete("outbox", item.id);
      } catch (error) {
        if (!isFinal(error)) throw error;
        await fail(item, errorMessage(error));
      }
    }

    const movements = pending.filter((i): i is OutboxItem & { kind: "movement"; payload: MovementPayload } => i.kind === "movement");
    for (let start = 0; start < movements.length; start += BATCH) {
      const batch = movements.slice(start, start + BATCH);
      const { results } = await api<SyncResponse>("sync/movements", {
        method: "POST",
        body: { movements: batch.map((i) => i.payload) },
      });
      for (const result of results) {
        const item = batch.find((i) => i.id === result.clientMovementId);
        if (!item) continue;
        if (result.outcome === "Rejected") await fail(item, codeMessage(result.code, result.message));
        else await database.delete("outbox", item.id);
      }
    }
  } catch {
    // No connection, expired session or a busy server: everything left stays pending for the next try.
  }
}

/** True when sending the same thing again can never work, so a person has to look at it. */
export function isFinal(error: unknown): boolean {
  return error instanceof ApiError && [400, 403, 404, 422].includes(error.status);
}

/** What this device already did to a lot and the server does not know yet, in the lot's unit. */
export function pendingDelta(items: OutboxItem[], lotId: string): number {
  return items.reduce((total, item) => {
    if (item.kind !== "movement" || item.state !== "pending" || item.payload.inventoryLotId !== lotId) return total;
    return total + (item.payload.type === "Adjustment" ? item.payload.quantity : -item.payload.quantity);
  }, 0);
}

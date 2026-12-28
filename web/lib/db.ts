import { openDB, type DBSchema, type IDBPDatabase } from "idb";
import type { IntakePayload, MovementPayload } from "./types";

interface OutboxBase {
  /** Also the id the API uses to recognize a retry (intake id or ClientMovementId). */
  id: string;
  userId: string;
  foodBankId: string;
  createdAt: number;
  /** What the person did, in their words, to show in the pending list. */
  label: string;
  state: "pending" | "failed";
  error?: string;
}

export type OutboxItem = OutboxBase & ({ kind: "intake"; payload: IntakePayload } | { kind: "movement"; payload: MovementPayload });

interface Schema extends DBSchema {
  /** Last answer of each read, so every screen opens without a connection. Cleared on sign-out. */
  cache: { key: string; value: { key: string; savedAt: number; data: unknown } };
  /** What this device saved and the server has not confirmed yet. Never cleared automatically. */
  outbox: { key: string; value: OutboxItem; indexes: { createdAt: number } };
}

let connection: Promise<IDBPDatabase<Schema>> | null = null;

export function db(): Promise<IDBPDatabase<Schema>> {
  connection ??= openDB<Schema>("bodega-abierta", 1, {
    upgrade(database) {
      database.createObjectStore("cache", { keyPath: "key" });
      database.createObjectStore("outbox", { keyPath: "id" }).createIndex("createdAt", "createdAt");
    },
  });
  return connection;
}

export async function readCache<T>(key: string): Promise<{ data: T; savedAt: number } | null> {
  const row = await (await db()).get("cache", key);
  return row ? { data: row.data as T, savedAt: row.savedAt } : null;
}

export async function writeCache(key: string, data: unknown): Promise<void> {
  await (await db()).put("cache", { key, savedAt: Date.now(), data });
}

export async function clearCache(): Promise<void> {
  await (await db()).clear("cache");
}

"use client";

import { useCallback, useEffect, useRef, useState, useSyncExternalStore } from "react";
import { api, apiAll } from "./api";
import { readCache, writeCache, type OutboxItem } from "./db";
import { errorMessage, OfflineError } from "./errors";
import { myOutbox, OUTBOX_EVENT } from "./outbox";
import { getUser, onSessionChange } from "./session";
import type { Beneficiary, Donor, FoodBank, Lot, Product, StorageLocation, User } from "./types";

export function useUser(): User | null {
  return useSyncExternalStore(onSessionChange, getUser, () => null);
}

/** False while rendering on the server and in the first client pass, when the session is not known yet. */
export function useReady(): boolean {
  return useSyncExternalStore(
    () => () => {},
    () => true,
    () => false,
  );
}

function subscribeOnline(listener: () => void) {
  window.addEventListener("online", listener);
  window.addEventListener("offline", listener);
  return () => {
    window.removeEventListener("online", listener);
    window.removeEventListener("offline", listener);
  };
}

export function useOnline(): boolean {
  return useSyncExternalStore(
    subscribeOnline,
    () => navigator.onLine,
    () => true,
  );
}

export function useOutbox(): { items: OutboxItem[]; reload: () => void } {
  const [items, setItems] = useState<OutboxItem[]>([]);
  const reload = useCallback(() => {
    void myOutbox().then(setItems);
  }, []);
  useEffect(() => {
    reload();
    window.addEventListener(OUTBOX_EVENT, reload);
    const stop = onSessionChange(reload);
    return () => {
      window.removeEventListener(OUTBOX_EVENT, reload);
      stop();
    };
  }, [reload]);
  return { items, reload };
}

export interface Loaded<T> {
  data: T | null;
  /** Shown from this device because the server could not be reached. */
  stale: boolean;
  savedAt: number | null;
  error: string | null;
  loading: boolean;
  reload: () => Promise<void>;
}

/**
 * Shows what this device already knows at once, then asks the server. Without a connection the saved copy
 * stays on screen. A null key loads nothing.
 */
export function useLoad<T>(key: string | null, load: () => Promise<T>): Loaded<T> {
  const [state, setState] = useState<Omit<Loaded<T>, "reload"> & { key: string | null }>({
    key: null, data: null, stale: false, savedAt: null, error: null, loading: true,
  });
  const loader = useRef(load);
  useEffect(() => {
    loader.current = load;
  });

  const reload = useCallback(async () => {
    if (!key) return;
    try {
      const data = await loader.current();
      setState({ key, data, stale: false, savedAt: Date.now(), error: null, loading: false });
      await writeCache(key, data);
    } catch (error) {
      setState((s) => {
        const mine = s.key === key ? s : { ...s, data: null, savedAt: null };
        const offline = error instanceof OfflineError;
        return {
          ...mine, key, stale: offline && mine.data !== null, loading: false,
          error: offline && mine.data !== null ? null : errorMessage(error),
        };
      });
    }
  }, [key]);

  useEffect(() => {
    if (!key) return;
    let current = true;
    void (async () => {
      const saved = await readCache<T>(key).catch(() => null);
      if (!current) return;
      setState({ key, data: saved?.data ?? null, savedAt: saved?.savedAt ?? null, stale: false, error: null, loading: true });
      await reload();
    })();
    const again = () => void reload();
    window.addEventListener("online", again);
    return () => {
      current = false;
      window.removeEventListener("online", again);
    };
  }, [key, reload]);

  // A new key must never show the previous key's rows, not even for one frame.
  return state.key === key
    ? { ...state, reload }
    : { data: null, stale: false, savedAt: null, error: null, loading: key !== null, reload };
}

export const useFoodBank = () => useLoad<FoodBank>("food-bank", () => api("food-bank"));
export const useDonors = () => useLoad<Donor[]>("donors", () => apiAll("donors"));
export const useProducts = () => useLoad<Product[]>("products", () => apiAll("products"));
export const useLocations = () => useLoad<StorageLocation[]>("locations", () => api("storage-locations"));
export const useBeneficiaries = () => useLoad<Beneficiary[]>("beneficiaries", () => apiAll("beneficiaries"));
export const useLots = () => useLoad<Lot[]>("lots", () => apiAll("inventory-lots?status=Available"));

/** Reloads when something this device captured has just reached the server. */
export function useReloadAfterSync(reload: () => Promise<void>): void {
  const { items } = useOutbox();
  const count = items.filter((i) => i.state === "pending").length;
  const previous = useRef(count);
  useEffect(() => {
    if (count < previous.current) void reload();
    previous.current = count;
  }, [count, reload]);
}

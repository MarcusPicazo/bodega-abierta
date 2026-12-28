import type { DonorType, ProductCategory, StorageType, Unit, Role, MovementType, BeneficiaryType } from "./types";

/** The API reasons in the food bank's local time; so does the app, whatever the phone's time zone is. */
export const TIME_ZONE = "America/Mexico_City";

const DAY_MS = 86_400_000;

/** Today as yyyy-MM-dd in the food bank's time zone. */
export function today(now: Date = new Date()): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone: TIME_ZONE }).format(now);
}

export function addDays(date: string, days: number): string {
  return new Date(Date.parse(`${date}T00:00:00Z`) + days * DAY_MS).toISOString().slice(0, 10);
}

/** Whole days from today to a yyyy-MM-dd date. 0 = today, negative = already past. */
export function daysUntil(date: string, from: string = today()): number {
  return Math.round((Date.parse(`${date}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / DAY_MS);
}

export function formatDate(date: string, style: "short" | "long" = "short"): string {
  return new Intl.DateTimeFormat("es-MX", {
    timeZone: "UTC",
    day: "numeric",
    month: style === "long" ? "long" : "short",
    year: style === "long" ? "numeric" : undefined,
  }).format(new Date(`${date}T00:00:00Z`));
}

export function formatDateTime(instant: string): string {
  return new Intl.DateTimeFormat("es-MX", {
    timeZone: TIME_ZONE,
    weekday: "short",
    day: "numeric",
    month: "short",
    hour: "numeric",
    minute: "2-digit",
  }).format(new Date(instant));
}

export function formatTime(instant: string): string {
  return new Intl.DateTimeFormat("es-MX", { timeZone: TIME_ZONE, hour: "numeric", minute: "2-digit" }).format(new Date(instant));
}

/** Calendar date (yyyy-MM-dd) of an instant, in the food bank's time zone. */
export function localDate(instant: string): string {
  return today(new Date(instant));
}

/** A local date and time (as typed) to an ISO string with Mexico City's fixed offset (no DST since 2022). */
export function toInstant(date: string, time: string): string {
  return `${date}T${time}:00-06:00`;
}

/**
 * An instant written in local time with its offset, as the API needs it: it takes "the day it was received"
 * from this text, so sending UTC would turn a delivery at 7 p.m. into the next day.
 */
export function localInstant(now: Date = new Date()): string {
  const time = new Intl.DateTimeFormat("en-GB", { timeZone: TIME_ZONE, hour: "2-digit", minute: "2-digit", second: "2-digit" }).format(now);
  return `${today(now)}T${time}-06:00`;
}

export function formatNumber(value: number, maximumFractionDigits = 3): string {
  return new Intl.NumberFormat("es-MX", { maximumFractionDigits }).format(value);
}

export function formatQuantity(value: number, unit: Unit): string {
  return unit === "Kilogram" ? `${formatNumber(value)} kg` : `${formatNumber(value, 0)} ${Math.abs(value) === 1 ? "pieza" : "piezas"}`;
}

export type Urgency = "expired" | "now" | "soon" | "later" | "none";

/** How soon a lot has to leave the warehouse. */
export function urgency(expiresOn: string | null, from: string = today()): Urgency {
  if (!expiresOn) return "none";
  const days = daysUntil(expiresOn, from);
  if (days < 0) return "expired";
  if (days <= 2) return "now";
  if (days <= 7) return "soon";
  return "later";
}

export function expiryText(expiresOn: string | null, from: string = today()): string {
  if (!expiresOn) return "Sin caducidad";
  const days = daysUntil(expiresOn, from);
  if (days < -1) return `Caducó hace ${-days} días`;
  if (days === -1) return "Caducó ayer";
  if (days === 0) return "Caduca hoy";
  if (days === 1) return "Caduca mañana";
  return `Caduca el ${formatDate(expiresOn)}`;
}

export const categoryNames: Record<ProductCategory, string> = {
  Grains: "Granos y semillas",
  FruitsAndVegetables: "Frutas y verduras",
  Dairy: "Lácteos",
  MeatAndFish: "Carne y pescado",
  Canned: "Enlatados",
  Bakery: "Panadería",
  Beverages: "Bebidas",
  Hygiene: "Higiene",
  Other: "Otros",
};

export const donorTypeNames: Record<DonorType, string> = {
  Business: "Empresa",
  Individual: "Persona",
  Government: "Gobierno",
  NonProfit: "Organización",
};

export const beneficiaryTypeNames: Record<BeneficiaryType, string> = {
  Household: "Familia",
  Organization: "Organización",
};

export const storageTypeNames: Record<StorageType, string> = {
  Dry: "Seco",
  Refrigerated: "Refrigerado",
  Frozen: "Congelado",
};

export const roleNames: Record<Role, string> = {
  Warehouse: "Bodega",
  Coordinator: "Coordinación",
  Donor: "Donante",
};

export const movementNames: Record<MovementType, string> = {
  Intake: "Recepción",
  Allocation: "Entrega",
  Release: "Devolución",
  Adjustment: "Ajuste por conteo",
  Waste: "Merma",
  Transfer: "Traspaso",
};

import type { Violation } from "./types";

/** No connection, or the server did not answer. What was being saved stays on the phone. */
export class OfflineError extends Error {
  constructor() {
    super("No hay conexión con el servidor.");
    this.name = "OfflineError";
  }
}

export interface Problem {
  status?: number;
  title?: string;
  detail?: string;
  code?: string;
  violations?: Violation[];
  errors?: Record<string, string[]>;
}

/** The API answered with an RFC 9457 problem. `message` is ready to show, in Spanish. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly problem: Problem,
  ) {
    super(describe(status, problem));
    this.name = "ApiError";
  }
}

/** The API's stable codes. The English detail it sends is for developers, not for the warehouse. */
const messages: Record<string, string> = {
  "beneficiary.inactive": "Ese beneficiario está inactivo.",
  "beneficiary.limit_exceeded": "Se pasa del límite de kilos que este beneficiario puede recibir en el periodo.",
  "distribution.not_scheduled": "Esta entrega ya no está programada.",
  "donor.inactive": "Ese donante está inactivo.",
  "donor.outside_dropoff_hours": "La recepción está fuera del horario que marcan las reglas.",
  "donor_portal.not_linked": "Tu cuenta todavía no está ligada a un donante. Pide al banco de alimentos que la ligue.",
  "expiry.soon": "Parte de esta comida caduca pronto.",
  "fefo.not_first_expiring": "Hay un lote del mismo producto que caduca antes. Entrega ese primero.",
  "inventory.insufficient": "No hay suficiente existencia para esa fecha.",
  "lot.already_expired": "Esa comida ya caducó; no se puede recibir.",
  "lot.expiry_required": "Este producto es perecedero: falta la fecha de caducidad.",
  "lot.insufficient_quantity": "El lote no tiene tanta existencia.",
  "lot.not_allocatable": "El lote no está disponible o caduca antes de la recolección.",
  "lot.quantity_not_positive": "La cantidad debe ser mayor que cero.",
  "movement.reason_required": "Falta escribir el motivo.",
  "pickup.capacity_exceeds_max": "El horario admite menos personas, según las reglas.",
  "pickup.outside_window": "Ese horario está fuera de los días u horas de recolección.",
  "policy.no_rules": "La versión no tiene reglas.",
  "policy.self_approval": "Quien envió estos cambios no puede aprobarlos. Lo tiene que hacer otra persona de coordinación.",
  "privacy.pending_distribution": "Todavía tiene una recolección programada. Primero entrégala.",
  "quantity.fractional_units": "Este producto se cuenta por pieza: usa números enteros.",
  "quantity.too_precise": "Usa como máximo tres decimales.",
  "slot.full": "Ese horario ya está lleno.",
  "slot.in_past": "Ese horario ya empezó.",
  "sync.adjustment_needs_coordinator": "Solo coordinación puede registrar un conteo.",
  "sync.beneficiary_not_found": "Falta decir quién recibió la comida.",
  "sync.in_future": "La fecha del celular está adelantada. Corrígela y vuelve a intentar.",
  "sync.lot_not_found": "Ese lote ya no existe.",
  "sync.reason_too_long": "El motivo es demasiado largo.",
  "tenant.mismatch": "Tu cuenta es de otro banco de alimentos.",
  "user.donor_link_not_allowed": "Solo una cuenta de donante se puede ligar a un donante.",
};

export function codeMessage(code: string | null | undefined, fallback?: string | null): string {
  return (code && messages[code]) || fallback || "No se pudo guardar.";
}

export function describe(status: number, problem: Problem): string {
  const errors = (problem.violations ?? []).filter((v) => v.severity === "Error");
  if (errors.length > 0) return errors.map((v) => codeMessage(v.code, v.message)).join(" ");
  if (problem.code) return codeMessage(problem.code, problem.detail);

  switch (status) {
    case 400:
      return "Revisa los datos: hay algo incompleto o mal escrito.";
    case 401:
      return "Tu sesión terminó. Vuelve a entrar.";
    case 403:
      return "Tu cuenta no tiene permiso para hacer esto.";
    case 404:
      return "Eso ya no existe o es de otro banco de alimentos.";
    case 409:
      return "Alguien más lo cambió al mismo tiempo o ya existe. Actualiza y vuelve a intentar.";
    case 412:
      return "Alguien más lo cambió mientras lo veías. Actualiza y vuelve a intentar.";
    case 429:
      return "Demasiados intentos. Espera un minuto.";
    default:
      return "El servidor tuvo un problema. Vuelve a intentar en un momento.";
  }
}

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : "Algo salió mal.";
}

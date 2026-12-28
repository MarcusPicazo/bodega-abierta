"use client";

import { useState } from "react";
import { Button, Empty, Field, LoadState, Notice, PageTitle, Sheet } from "@/components/ui";
import { api } from "@/lib/api";
import { errorMessage } from "@/lib/errors";
import { formatDate, formatDateTime, formatNumber, localDate } from "@/lib/format";
import { useLoad, useUser } from "@/lib/hooks";
import type { PolicyRule, PolicySet } from "@/lib/types";

const days: Record<string, string> = { Monday: "lunes", Tuesday: "martes", Wednesday: "miércoles", Thursday: "jueves", Friday: "viernes", Saturday: "sábado", Sunday: "domingo" };

/** One rule in a sentence anybody in the warehouse can read. */
function ruleText({ type, parameters: p }: PolicyRule): string {
  const week = () => `${new Intl.ListFormat("es-MX").format((p.days as string[]).map((d) => days[d] ?? d))}, de ${p.open} a ${p.close}`;
  switch (type) {
    case "FefoAllocation":
      return "Sale primero lo que caduca primero.";
    case "ExpiryAlert":
      return `Avisar cuando falten ${p.daysBeforeExpiry} días o menos para que caduque.`;
    case "PickupWindow":
      return `Se recoge ${week()}${p.maxSlotCapacity ? `, máximo ${p.maxSlotCapacity} entregas por horario` : ""}.`;
    case "BeneficiaryLimit":
      return `Cada beneficiario recibe hasta ${formatNumber(Number(p.maxKg))} kg cada ${p.periodDays} días.`;
    case "DonorDropOffHours":
      return `Se reciben donativos ${week()}.`;
  }
}

export default function Rules() {
  const user = useUser();
  const list = useLoad<PolicySet[]>("policies", () => api("policies"));
  const [rejecting, setRejecting] = useState<PolicySet | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const active = list.data?.find((p) => p.status === "Active");
  const pending = list.data?.filter((p) => p.status === "PendingApproval") ?? [];

  async function act(policy: PolicySet, action: "approve" | "reject", body?: unknown) {
    setBusy(true);
    setError(null);
    try {
      await api(`policies/${policy.id}/${action}`, { method: "POST", version: policy.rowVersion, body });
      setRejecting(null);
      await list.reload();
    } catch (e) {
      setError(errorMessage(e));
    }
    setBusy(false);
  }

  return (
    <>
      <PageTitle back={{ href: "/mas", label: "Más" }}>Reglas de la bodega</PageTitle>
      <LoadState of={list} />
      {error && !rejecting && <div className="mb-4"><Notice tone="error">{error}</Notice></div>}

      {pending.map((policy) => (
        <section key={policy.id} className="mb-8 rounded-xl border-2 border-brand bg-white p-5">
          <h2 className="text-[20px] font-bold">Versión {policy.version}, por aprobar</h2>
          {policy.description && <p className="mt-1 text-[16px]">{policy.description}</p>}
          <RuleList policy={policy} />
          {policy.submittedAt && <p className="mt-3 text-[15px] text-quiet">Enviada: {formatDateTime(policy.submittedAt)}</p>}
          {policy.submittedBy === user?.id ? (
            <p className="mt-3 text-[16px]">Tú la enviaste, así que la tiene que aprobar otra persona de coordinación.</p>
          ) : user?.role === "Coordinator" ? (
            <div className="mt-4 grid grid-cols-2 gap-3">
              <Button busy={busy && !rejecting} onClick={() => void act(policy, "approve")}>Aprobar</Button>
              <Button tone="plain" onClick={() => { setError(null); setRejecting(policy); }}>Rechazar</Button>
            </div>
          ) : (
            <p className="mt-3 text-[16px]">La aprueba una persona de coordinación.</p>
          )}
        </section>
      ))}

      {active ? (
        <section>
          <h2 className="text-[20px] font-bold">Reglas vigentes</h2>
          <RuleList policy={active} />
          <p className="mt-3 text-[15px] text-quiet">Versión {active.version}{active.approvedAt && `, aprobada el ${formatDate(localDate(active.approvedAt), "long")}`}.</p>
        </section>
      ) : (
        list.data && <Empty title="No hay reglas vigentes"><p>Mientras tanto, los lotes se eligen por caducidad y no hay límites ni horarios.</p></Empty>
      )}

      {rejecting && (
        <Sheet title={`Rechazar la versión ${rejecting.version}`} onClose={() => setRejecting(null)}>
          <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void act(rejecting, "reject", { reason: String(new FormData(e.currentTarget).get("reason")) }); }}>
            <Field label="Qué hay que cambiar"><textarea name="reason" className="field min-h-[110px]" required maxLength={500} /></Field>
            {error && <Notice tone="error">{error}</Notice>}
            <Button type="submit" tone="danger" busy={busy} className="w-full">Rechazar</Button>
          </form>
        </Sheet>
      )}
    </>
  );
}

function RuleList({ policy }: { policy: PolicySet }) {
  return (
    <ul className="mt-3 divide-y divide-line border-y border-line">
      {policy.rules.map((rule) => <li key={rule.id} className="py-3 text-[17px] leading-snug">{ruleText(rule)}</li>)}
    </ul>
  );
}

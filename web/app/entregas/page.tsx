"use client";

import Link from "next/link";
import { ButtonLink, Empty, Icon, LoadState, PageTitle } from "@/components/ui";
import { apiAll } from "@/lib/api";
import { addDays, daysUntil, formatDate, formatTime, localDate, today, toInstant } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import type { DistributionSummary } from "@/lib/types";

function dayTitle(date: string): string {
  const days = daysUntil(date);
  if (days === 0) return "Hoy";
  if (days === 1) return "Mañana";
  if (days === -1) return "Ayer";
  return formatDate(date, "long");
}

export default function Deliveries() {
  // A week back: whoever did not come yesterday still has to be closed.
  const from = addDays(today(), -7);
  const list = useLoad<DistributionSummary[]>("deliveries", () => apiAll(`distributions?from=${encodeURIComponent(toInstant(from, "00:00"))}`));
  const rows = list.data ?? [];
  const pending = rows.filter((r) => r.status === "Scheduled");
  const days = [...new Set(pending.map((r) => localDate(r.scheduledFor)))].sort();
  const delivered = rows.filter((r) => r.status === "PickedUp").reverse().slice(0, 10);

  return (
    <>
      <PageTitle>Entregas</PageTitle>
      <ButtonLink href="/entregas/nueva" className="w-full"><Icon name="plus" size={20} /> Programar entrega</ButtonLink>
      <div className="mt-6">
        <LoadState of={list} />
        {list.data && pending.length === 0 && (
          <Empty title="No hay entregas pendientes">
            <p>Si alguien ya está en la puerta, abre el lote en Inventario y toca Entregar.</p>
          </Empty>
        )}
        {days.map((day) => (
          <section key={day} className="mb-6">
            <h2 className={`mb-1 text-[20px] font-bold ${daysUntil(day) < 0 ? "text-now" : ""}`}>{dayTitle(day)}{daysUntil(day) < 0 && ", sin confirmar"}</h2>
            <Rows rows={pending.filter((r) => localDate(r.scheduledFor) === day)} />
          </section>
        ))}
        {delivered.length > 0 && (
          <section className="mt-8">
            <h2 className="mb-1 text-[20px] font-bold">Ya entregadas</h2>
            <Rows rows={delivered} withDay />
          </section>
        )}
      </div>
    </>
  );
}

function Rows({ rows, withDay = false }: { rows: DistributionSummary[]; withDay?: boolean }) {
  return (
    <ul className="divide-y divide-line">
      {rows.map((row) => (
        <li key={row.id}>
          <Link href={`/entregas/comprobante?id=${row.id}`} className="flex min-h-[64px] items-center gap-4 py-2 text-[17px]">
            <span className="w-[104px] shrink-0 whitespace-nowrap font-bold">{withDay ? formatDate(localDate(row.scheduledFor)) : formatTime(row.scheduledFor)}</span>
            <span className="min-w-0 flex-1">
              <span className="block font-medium">{row.beneficiaryName}</span>
              <span className="block text-[15px] text-quiet">{new Set(row.allocations.map((a) => a.productId)).size === 1 ? "1 producto" : `${new Set(row.allocations.map((a) => a.productId)).size} productos`}</span>
            </span>
            <Icon name="next" size={20} />
          </Link>
        </li>
      ))}
    </ul>
  );
}

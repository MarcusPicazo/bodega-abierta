"use client";

import { useState } from "react";
import { LotRow } from "@/components/LotRow";
import { lastDays, Period, type Range } from "@/components/Period";
import { Button, LoadState, PageTitle } from "@/components/ui";
import { api } from "@/lib/api";
import { download, toCsv } from "@/lib/csv";
import { formatDate, formatNumber } from "@/lib/format";
import { useFoodBank, useLoad, useLocations, useProducts } from "@/lib/hooks";
import type { ImpactReport, Lot } from "@/lib/types";

export default function Dashboard() {
  const [range, setRange] = useState<Range>(() => lastDays(30));
  const report = useLoad<ImpactReport>(`impact-${range.from}-${range.to}`, () => api(`reports/impact?from=${range.from}&to=${range.to}`));
  const conflicts = useLoad<Lot[]>("conflicts", () => api("inventory-lots/conflicts"));
  const products = useProducts();
  const locations = useLocations();
  const foodBank = useFoodBank();
  const r = report.data;

  function exportCsv() {
    if (!r) return;
    download(
      `impacto-${r.from}-a-${r.to}.csv`,
      toCsv([
        ["Banco de alimentos", foodBank.data?.name ?? ""],
        ["Desde", r.from],
        ["Hasta", r.to],
        ["Kilos rescatados", r.kilogramsRescued],
        ["Kilos entregados", r.kilogramsDistributed],
        ["Kilos de merma", r.kilogramsWasted],
        ["Merma (%)", r.wastePercent],
        ["Piezas rescatadas", r.unitsRescued],
        ["Piezas entregadas", r.unitsDistributed],
        ["Piezas de merma", r.unitsWasted],
        ["Raciones equivalentes (estimado)", r.rationsEquivalent],
        ["CO2e evitado en kg (estimado)", r.co2eAvoidedKg],
        ["Factor: kg por ración", r.factors.kilogramsPerRation],
        ["Factor: kg CO2e por kg de comida", r.factors.co2eKgPerKgFood],
      ]),
      "text/csv",
    );
  }

  return (
    <>
      <PageTitle back={{ href: "/mas", label: "Más" }}>Panel</PageTitle>

      {(conflicts.data?.length ?? 0) > 0 && (
        <section className="mb-8">
          <h2 className="text-[20px] font-bold text-now">Lotes por contar</h2>
          <p className="mb-3 mt-1 text-[16px] text-quiet">Salió más comida de la registrada, casi siempre porque dos celulares sin conexión usaron el mismo lote. Abre el lote y registra el conteo.</p>
          <ul className="space-y-2">
            {conflicts.data!.map((lot) => (
              <li key={lot.id}>
                <LotRow lot={lot} product={products.data?.find((p) => p.id === lot.productId)} location={locations.data?.find((l) => l.id === lot.storageLocationId)} />
              </li>
            ))}
          </ul>
        </section>
      )}

      <Period value={range} onChange={setRange} />
      <div className="mt-5"><LoadState of={report} /></div>
      {r && (
        <>
          <Flow report={r} />
          <p className="mt-6 text-[17px] leading-relaxed">
            Lo entregado equivale a unas <strong>{formatNumber(r.rationsEquivalent)} raciones</strong>. Rescatar esta comida evitó unos <strong>{formatNumber(r.co2eAvoidedKg, 1)} kg de CO₂e</strong>.
          </p>
          <p className="mt-2 text-[15px] text-quiet">
            Son estimaciones: {formatNumber(r.factors.kilogramsPerRation)} kg por ración y {formatNumber(r.factors.co2eKgPerKgFood)} kg de CO₂e por kilo de comida. Dilo así cuando publiques estas cifras. Los productos por pieza se cuentan aparte porque no se sabe cuánto pesan.
          </p>
          <Button tone="plain" className="mt-5 w-full" onClick={exportCsv}>Descargar para Excel (CSV)</Button>
        </>
      )}
    </>
  );
}

/** Rescued, delivered and wasted on one scale, so the three are compared by length and not by reading. */
function Flow({ report: r }: { report: ImpactReport }) {
  const max = Math.max(r.kilogramsRescued, r.kilogramsDistributed, r.kilogramsWasted, 1);
  const rows = [
    { name: "Rescatados", kg: r.kilogramsRescued, pieces: r.unitsRescued, color: "bg-brand" },
    { name: "Entregados", kg: r.kilogramsDistributed, pieces: r.unitsDistributed, color: "bg-later" },
    { name: "Merma", kg: r.kilogramsWasted, pieces: r.unitsWasted, color: "bg-now", extra: r.wastePercent === null ? undefined : `${formatNumber(r.wastePercent, 1)} % de lo rescatado` },
  ];
  return (
    <figure>
      <figcaption className="mb-3 text-[16px] text-quiet">Del {formatDate(r.from, "long")} al {formatDate(r.to, "long")}</figcaption>
      <dl className="space-y-4">
        {rows.map((row) => (
          <div key={row.name}>
            <div className="flex items-baseline justify-between gap-3">
              <dt className="text-[17px] font-medium">{row.name}</dt>
              <dd className="text-[24px] font-bold tracking-[-0.02em]">{formatNumber(row.kg, 1)} kg</dd>
            </div>
            <div aria-hidden className="mt-1 h-3 rounded-[3px] bg-[#e7e4ee]">
              <div className={`h-full rounded-[3px] ${row.color}`} style={{ width: `${Math.max(0, (row.kg / max) * 100)}%` }} />
            </div>
            {(row.pieces !== 0 || row.extra) && (
              <p className="mt-1 text-[15px] text-quiet">{[row.extra, row.pieces !== 0 && `y ${formatNumber(row.pieces, 0)} piezas`].filter(Boolean).join(", ")}</p>
            )}
          </div>
        ))}
      </dl>
    </figure>
  );
}

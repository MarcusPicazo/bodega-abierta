"use client";

import { useState } from "react";
import { Period, thisYear, type Range } from "@/components/Period";
import { Button, Empty, LoadState } from "@/components/ui";
import { api } from "@/lib/api";
import { clearCache } from "@/lib/db";
import { formatDate, formatNumber, formatQuantity, localDate } from "@/lib/format";
import { useFoodBank, useLoad } from "@/lib/hooks";
import { logout } from "@/lib/session";
import type { DonorPortal } from "@/lib/types";

export default function DonorPage() {
  const [range, setRange] = useState<Range>(thisYear);
  const foodBank = useFoodBank();
  const portal = useLoad<DonorPortal>(`donor-${range.from}-${range.to}`, () => api(`donor-portal?from=${range.from}&to=${range.to}`));
  const data = portal.data;
  const onlyPieces = !!data && data.kilogramsDonated === 0 && data.unitsDonated > 0;

  return (
    <>
      <header className="-mx-4 -mt-3 mb-6 bg-brand px-5 pb-8 pt-8 text-white sm:mx-0 sm:mt-3 sm:rounded-2xl">
        <p className="text-[17px] text-[#e4dbff]">{data ? `${data.donorName}, esto donaste` : "Tus donativos"}{foodBank.data && ` a ${foodBank.data.name}`}</p>
        <p className="mt-2 text-[56px] font-extrabold leading-none tracking-[-0.045em]">{!data ? "…" : onlyPieces ? formatQuantity(data.unitsDonated, "Unit") : `${formatNumber(data.kilogramsDonated, 1)} kg`}</p>
        {data && data.unitsDonated > 0 && !onlyPieces && <p className="mt-2 text-[18px]">y {formatQuantity(data.unitsDonated, "Unit")} de otros productos</p>}
      </header>
      <Period value={range} onChange={setRange} />
      <div className="mt-5"><LoadState of={portal} /></div>
      {data && (
        <>
          {data.kilogramsDonated > 0 && (
            <>
              <p className="text-[18px] leading-relaxed">Alcanza para unas <strong>{formatNumber(data.rationsEquivalent)} raciones</strong> y evitó unos <strong>{formatNumber(data.co2eAvoidedKg, 1)} kg de CO₂e</strong>.</p>
              <p className="mt-1 text-[15px] text-quiet">Son estimaciones: {formatNumber(data.factors.kilogramsPerRation)} kg por ración y {formatNumber(data.factors.co2eKgPerKgFood)} kg de CO₂e por kilo.</p>
            </>
          )}
          <h2 className="mb-1 mt-8 text-[20px] font-bold">Tus entregas</h2>
          {data.donations.length === 0 && <Empty title="No hay donativos en estas fechas" />}
          <ul className="divide-y divide-line">
            {data.donations.map((d) => (
              <li key={d.id} className="py-4">
                <p className="text-[17px] font-semibold">{formatDate(localDate(d.receivedAt), "long")}</p>
                <ul className="mt-1 text-[16px]">
                  {d.lines.map((line, i) => <li key={i} className="flex justify-between gap-4 py-0.5"><span>{line.productName}</span><span className="shrink-0 font-medium">{formatQuantity(line.quantity, line.unit)}</span></li>)}
                </ul>
              </li>
            ))}
          </ul>
          <p className="mt-6 text-[15px] text-quiet">Esta página es informativa. No es un recibo deducible de impuestos.</p>
        </>
      )}
      <Button tone="plain" className="no-print mt-6 w-full" onClick={() => void clearCache().then(logout)}>Salir</Button>
    </>
  );
}

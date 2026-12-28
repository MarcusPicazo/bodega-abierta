"use client";

import Link from "next/link";
import { LotRow } from "@/components/LotRow";
import { ButtonLink, Empty, Icon, LoadState, Notice, PageTitle } from "@/components/ui";
import { api, apiAll } from "@/lib/api";
import { addDays, daysUntil, formatTime, localDate, today, toInstant } from "@/lib/format";
import { useFoodBank, useLoad, useLocations, useLots, useOutbox, useProducts, useReloadAfterSync, useUser } from "@/lib/hooks";
import { pendingDelta } from "@/lib/outbox";
import type { DistributionSummary, Lot } from "@/lib/types";

export default function Home() {
  const user = useUser();
  const foodBank = useFoodBank();
  const lots = useLots();
  const products = useProducts();
  const locations = useLocations();
  const { items } = useOutbox();
  const day = today();
  const pickups = useLoad<DistributionSummary[]>(`pickups-${day}`, () =>
    apiAll(`distributions?status=Scheduled&from=${encodeURIComponent(toInstant(day, "00:00"))}&to=${encodeURIComponent(toInstant(addDays(day, 1), "00:00"))}`),
  );
  const conflicts = useLoad<Lot[]>(user?.role === "Coordinator" ? "conflicts" : null, () => api("inventory-lots/conflicts"));
  useReloadAfterSync(lots.reload);

  const urgent = (lots.data ?? [])
    .map((lot) => ({ lot, pending: pendingDelta(items, lot.id) }))
    .filter(({ lot, pending }) => lot.expiresOn && daysUntil(lot.expiresOn) <= 7 && lot.quantityOnHand + pending > 0);

  return (
    <>
      <PageTitle>{foodBank.data?.name ?? "Bodega Abierta"}</PageTitle>

      {(conflicts.data?.length ?? 0) > 0 && (
        <Link href="/panel" className="mb-5 block">
          <Notice tone="error">
            <span className="flex items-center justify-between gap-3">
              {conflicts.data!.length === 1 ? "Un lote no cuadra. Hay que contarlo." : `${conflicts.data!.length} lotes no cuadran. Hay que contarlos.`}
              <Icon name="next" size={20} />
            </span>
          </Notice>
        </Link>
      )}

      <section aria-labelledby="urge">
        <h2 id="urge" className="mb-3 text-[20px] font-bold">Sacar primero</h2>
        <LoadState of={lots} />
        {lots.data?.length === 0 && (
          <Empty title="La bodega está vacía">
            <p>Registra el primer donativo para empezar.</p>
            <ButtonLink href="/recibir" className="mt-4">Recibir donativo</ButtonLink>
          </Empty>
        )}
        {lots.data && lots.data.length > 0 && urgent.length === 0 && <Empty title="Nada caduca esta semana" />}
        <ul className="space-y-2">
          {urgent.slice(0, 5).map(({ lot, pending }) => (
            <li key={lot.id}>
              <LotRow lot={lot} pending={pending} product={products.data?.find((p) => p.id === lot.productId)} location={locations.data?.find((l) => l.id === lot.storageLocationId)} />
            </li>
          ))}
        </ul>
        {urgent.length > 5 && (
          <Link href="/inventario" className="mt-1 inline-flex min-h-12 items-center text-[16px] font-semibold text-brand">Ver los {urgent.length} que urgen</Link>
        )}
      </section>

      <section aria-labelledby="hoy" className="mt-8">
        <h2 id="hoy" className="mb-3 text-[20px] font-bold">Recogen hoy</h2>
        <LoadState of={pickups} />
        {pickups.data?.length === 0 && <p className="text-[16px] text-quiet">Nadie tiene recolección programada para hoy.</p>}
        <ul className="divide-y divide-line">
          {pickups.data?.filter((p) => localDate(p.scheduledFor) === day).map((pickup) => (
            <li key={pickup.id}>
              <Link href={`/entregas/comprobante?id=${pickup.id}`} className="flex min-h-[60px] items-center gap-4 py-2 text-[17px]">
                <span className="w-[104px] shrink-0 whitespace-nowrap font-bold">{formatTime(pickup.scheduledFor)}</span>
                <span className="min-w-0 flex-1 font-medium">{pickup.beneficiaryName}</span>
                <Icon name="next" size={20} />
              </Link>
            </li>
          ))}
        </ul>
      </section>
    </>
  );
}

"use client";

import { useMemo, useState } from "react";
import { LotRow } from "@/components/LotRow";
import { normalize } from "@/components/Picker";
import { ButtonLink, Empty, LoadState, PageTitle } from "@/components/ui";
import { formatQuantity, urgency, type Urgency } from "@/lib/format";
import { useLocations, useLots, useOutbox, useProducts, useReloadAfterSync } from "@/lib/hooks";
import { pendingDelta } from "@/lib/outbox";

const groups: { level: Urgency; title: string }[] = [
  { level: "expired", title: "Ya caducó" },
  { level: "now", title: "De hoy a pasado mañana" },
  { level: "soon", title: "Esta semana" },
  { level: "later", title: "Más adelante" },
  { level: "none", title: "Sin caducidad" },
];

export default function Inventory() {
  const lots = useLots();
  const products = useProducts();
  const locations = useLocations();
  const { items } = useOutbox();
  const [text, setText] = useState("");
  useReloadAfterSync(lots.reload);

  const rows = useMemo(() => {
    const wanted = normalize(text);
    return (lots.data ?? [])
      .map((lot) => ({
        lot,
        pending: pendingDelta(items, lot.id),
        product: products.data?.find((p) => p.id === lot.productId),
        location: locations.data?.find((l) => l.id === lot.storageLocationId),
      }))
      .filter((r) => r.lot.quantityOnHand + r.pending > 0)
      .filter((r) => !wanted || normalize(`${r.product?.name} ${r.location?.code} ${r.location?.name}`).includes(wanted));
  }, [lots.data, products.data, locations.data, items, text]);

  const kilos = rows.filter((r) => r.lot.unit === "Kilogram").reduce((sum, r) => sum + r.lot.quantityOnHand + r.pending, 0);
  const pieces = rows.filter((r) => r.lot.unit === "Unit").reduce((sum, r) => sum + r.lot.quantityOnHand + r.pending, 0);

  return (
    <>
      <PageTitle>Inventario</PageTitle>
      <input className="field" type="search" aria-label="Buscar producto o lugar" placeholder="Buscar producto o lugar" value={text} onChange={(e) => setText(e.target.value)} />
      {rows.length > 0 && (
        <p className="mb-1 mt-3 text-[16px] text-quiet">
          Hay {formatQuantity(kilos, "Kilogram")}
          {pieces > 0 && ` y ${formatQuantity(pieces, "Unit")}`}
        </p>
      )}
      <div className="mt-3">
        <LoadState of={lots} />
      </div>
      {lots.data?.length === 0 && (
        <Empty title="La bodega está vacía">
          <ButtonLink href="/recibir" className="mt-3">Recibir donativo</ButtonLink>
        </Empty>
      )}
      {lots.data && lots.data.length > 0 && rows.length === 0 && <Empty title={`Nada coincide con “${text}”`} />}
      {groups.map(({ level, title }) => {
        const group = rows.filter((r) => urgency(r.lot.expiresOn) === level);
        if (group.length === 0) return null;
        return (
          <section key={level} className="mt-5">
            <h2 className="mb-2 text-[18px] font-bold">{title}</h2>
            <ul className="space-y-2">
              {group.map((row) => (
                <li key={row.lot.id}>
                  <LotRow {...row} />
                </li>
              ))}
            </ul>
          </section>
        );
      })}
    </>
  );
}

"use client";

import { useSearchParams } from "next/navigation";
import { Suspense, useState } from "react";
import { Button, LoadState, Notice, PageTitle } from "@/components/ui";
import { api } from "@/lib/api";
import { errorMessage } from "@/lib/errors";
import { formatDateTime, formatQuantity } from "@/lib/format";
import { useBeneficiaries, useFoodBank, useLoad, useProducts } from "@/lib/hooks";
import type { Distribution } from "@/lib/types";

export default function DeliveryPage() {
  return (
    <Suspense>
      <Delivery id={useSearchParams().get("id") ?? ""} />
    </Suspense>
  );
}

const status = { Scheduled: "Programada", PickedUp: "Entregada", Cancelled: "Cancelada" } as const;

function Delivery({ id }: { id: string }) {
  const delivery = useLoad<Distribution>(id ? `delivery-${id}` : null, () => api(`distributions/${id}`));
  const foodBank = useFoodBank();
  const products = useProducts();
  const beneficiaries = useBeneficiaries();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const data = delivery.data;

  async function confirm() {
    setBusy(true);
    setError(null);
    try {
      await api(`distributions/${id}/pickup`, { method: "POST" });
      await delivery.reload();
    } catch (e) {
      setError(errorMessage(e));
    }
    setBusy(false);
  }

  return (
    <>
      <PageTitle back={{ href: "/entregas", label: "Entregas" }}>{beneficiaries.data?.find((b) => b.id === data?.beneficiaryId)?.name ?? "Entrega"}</PageTitle>
      <LoadState of={delivery} />
      {data && (
        <div className="space-y-5">
          <p className="text-[18px]">
            <strong>{status[data.status]}</strong>
            <br />
            {data.status === "PickedUp" ? "Tenían cita el" : "Recogen el"} {formatDateTime(data.scheduledFor)}
          </p>
          <table className="w-full text-[17px]">
            <caption className="sr-only">Productos de la entrega</caption>
            <tbody className="divide-y divide-line border-y border-line">
              {data.allocations.map((a) => (
                <tr key={a.inventoryLotId}>
                  <th scope="row" className="py-3 pr-3 text-left font-medium">{products.data?.find((p) => p.id === a.productId)?.name ?? "Producto"}</th>
                  <td className="py-3 text-right font-bold">{formatQuantity(a.quantity, a.unit)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="text-[15px] text-quiet">
            Comprobante interno{foodBank.data ? ` de ${foodBank.data.name}` : ""}. Sirve para el control de la bodega. <strong>No es un recibo deducible de impuestos ni un documento fiscal.</strong>
          </p>
          {error && <Notice tone="error">{error}</Notice>}
          <div className="no-print grid gap-3">
            {data.status === "Scheduled" && <Button busy={busy} onClick={() => void confirm()}>Confirmar que recogieron</Button>}
            <Button tone="plain" onClick={() => window.print()}>Imprimir comprobante</Button>
          </div>
        </div>
      )}
    </>
  );
}

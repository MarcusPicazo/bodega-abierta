"use client";

import { useSearchParams } from "next/navigation";
import { Suspense, useState } from "react";
import { Picker } from "@/components/Picker";
import { parseQuantity, QuantityInput } from "@/components/QuantityInput";
import { BeneficiaryForm } from "@/components/quick-forms";
import { Button, DayTag, LoadState, Notice, PageTitle, Sheet } from "@/components/ui";
import { api } from "@/lib/api";
import { expiryText, formatDateTime, formatQuantity, localInstant, movementNames, urgency } from "@/lib/format";
import { useBeneficiaries, useLoad, useLocations, useLots, useOutbox, useProducts, useReloadAfterSync, useUser } from "@/lib/hooks";
import { pendingDelta, submit } from "@/lib/outbox";
import type { Ledger, Lot, MovementPayload } from "@/lib/types";

type Action = MovementPayload["type"];
const wasteReasons = ["Caducó", "Se echó a perder", "Empaque roto", "Se perdió el frío", "Otro"];

export default function LotPage() {
  return (
    <Suspense>
      <LotDetail id={useSearchParams().get("id") ?? ""} />
    </Suspense>
  );
}

function LotDetail({ id }: { id: string }) {
  const user = useUser();
  const list = useLots();
  const listed = list.data?.find((l) => l.id === id);
  const detail = useLoad<Lot>(id ? `lot-${id}` : null, () => api(`inventory-lots/${id}`));
  const lot = detail.data ?? listed;
  const ledger = useLoad<Ledger>(id ? `ledger-${id}` : null, () => api(`inventory-lots/${id}/movements`));
  const products = useProducts();
  const locations = useLocations();
  const { items } = useOutbox();
  const [action, setAction] = useState<Action | null>(null);
  const [saved, setSaved] = useState<string | null>(null);
  useReloadAfterSync(async () => {
    await Promise.all([detail.reload(), ledger.reload()]);
  });

  const back = { href: "/inventario", label: "Inventario" };
  if (!lot) {
    return (
      <>
        <PageTitle back={back}>Lote</PageTitle>
        <LoadState of={detail} />
      </>
    );
  }

  const product = products.data?.find((p) => p.id === lot.productId);
  const location = locations.data?.find((l) => l.id === lot.storageLocationId);
  const waiting = pendingDelta(items, lot.id);
  const onHand = lot.quantityOnHand + waiting;
  const expired = urgency(lot.expiresOn) === "expired";

  return (
    <>
      <PageTitle back={back}>{product?.name ?? "Producto"}</PageTitle>
      <div className="flex items-center gap-5">
        <DayTag expiresOn={lot.expiresOn} size="page" />
        <div>
          <p className="text-[34px] font-extrabold leading-none tracking-[-0.03em]">{formatQuantity(onHand, lot.unit)}</p>
          <p className="mt-2 text-[16px] text-quiet">
            {expiryText(lot.expiresOn)}
            <br />
            {location ? `${location.code}, ${location.name}` : ""}
          </p>
        </div>
      </div>

      <div className="mt-5 space-y-3">
        {saved && <Notice tone="ok">{saved}</Notice>}
        {onHand < 0 && <Notice tone="error">Salió más comida de la registrada. Cuenta lo que hay y registra el conteo.</Notice>}
        {expired && onHand > 0 && <Notice tone="warn">Ya caducó: no se entrega. Sácalo y regístralo como merma.</Notice>}
        <div className={`grid gap-3 ${expired ? "" : "grid-cols-2"}`}>
          {!expired && <Button onClick={() => setAction("Allocation")} disabled={onHand <= 0}>Entregar</Button>}
          <Button tone={expired ? "main" : "plain"} onClick={() => setAction("Waste")} disabled={onHand <= 0}>Registrar merma</Button>
        </div>
        {user?.role === "Coordinator" && (
          <Button tone="plain" className="w-full" onClick={() => setAction("Adjustment")}>Registrar conteo</Button>
        )}
      </div>

      <section className="mt-8">
        <h2 className="mb-1 text-[20px] font-bold">Movimientos</h2>
        <LoadState of={ledger} />
        <ol className="divide-y divide-line">
          {[...(ledger.data?.movements ?? [])].reverse().map((movement) => (
            <li key={movement.id} className="flex items-start justify-between gap-4 py-3">
              <span>
                <span className="block text-[17px] font-medium">{movementNames[movement.type]}</span>
                <span className="block text-[15px] text-quiet">{formatDateTime(movement.occurredAt)}</span>
                {movement.reason && <span className="block text-[15px] text-quiet">{movement.reason}</span>}
              </span>
              <span className="shrink-0 text-[17px] font-semibold">
                {movement.quantity > 0 ? "+" : "−"}
                {formatQuantity(Math.abs(movement.quantity), lot.unit)}
              </span>
            </li>
          ))}
        </ol>
      </section>

      {action && (
        <MovementSheet
          action={action}
          lot={lot}
          productName={product?.name ?? "producto"}
          onHand={onHand}
          onClose={() => setAction(null)}
          onSaved={(text) => {
            setAction(null);
            setSaved(text);
          }}
        />
      )}
    </>
  );
}

const sheetTitles: Record<Action, string> = { Allocation: "Entregar", Waste: "Registrar merma", Adjustment: "Registrar conteo" };

function MovementSheet({ action, lot, productName, onHand, onClose, onSaved }: { action: Action; lot: Lot; productName: string; onHand: number; onClose: () => void; onSaved: (text: string) => void }) {
  const beneficiaries = useBeneficiaries();
  const [quantity, setQuantity] = useState("");
  const [beneficiaryId, setBeneficiaryId] = useState<string | null>(null);
  const [reason, setReason] = useState("");
  const [other, setOther] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function save(event: React.FormEvent) {
    event.preventDefault();
    const typed = action === "Adjustment" && quantity.trim() === "0" ? 0 : parseQuantity(quantity, lot.unit);
    if (typed === null) return setError(lot.unit === "Unit" ? "Escribe cuántas piezas, en números enteros." : "Escribe cuántos kilos, con máximo tres decimales.");
    if (action !== "Adjustment" && typed > onHand) return setError(`Solo quedan ${formatQuantity(onHand, lot.unit)}.`);
    if (action === "Allocation" && !beneficiaryId) return setError("Elige quién recibe la comida.");
    const why = reason === "Otro" ? other.trim() : reason;
    if (action === "Waste" && !why) return setError("Elige el motivo.");

    // A count says how much there is; the ledger stores the difference.
    const difference = Math.round((typed - onHand) * 1000) / 1000;
    if (action === "Adjustment" && difference === 0) return onSaved("El conteo coincide con el sistema. No hubo nada que corregir.");

    setBusy(true);
    setError(null);
    const id = crypto.randomUUID();
    const result = await submit({
      id,
      kind: "movement",
      label: `${sheetTitles[action]}: ${formatQuantity(typed, lot.unit)} de ${productName}`,
      payload: {
        clientMovementId: id,
        inventoryLotId: lot.id,
        type: action,
        quantity: action === "Adjustment" ? difference : typed,
        occurredAt: localInstant(),
        beneficiaryId: action === "Allocation" ? beneficiaryId : null,
        reason: action === "Waste" ? why : action === "Adjustment" ? `Conteo físico: hay ${formatQuantity(typed, lot.unit)}` : null,
      },
    });
    setBusy(false);
    if (result.status === "failed") return setError(result.message);
    onSaved(result.status === "queued" ? "Guardado en este celular. Se sube solo cuando haya conexión." : action === "Allocation" ? "Entrega registrada." : action === "Waste" ? "Merma registrada." : "Conteo registrado.");
  }

  return (
    <Sheet title={sheetTitles[action]} onClose={onClose}>
      <form onSubmit={save} className="space-y-5">
        <p className="text-[16px] text-quiet">
          {productName}. {action === "Adjustment" ? `El sistema dice ${formatQuantity(onHand, lot.unit)}.` : `Quedan ${formatQuantity(onHand, lot.unit)}.`}
        </p>
        <QuantityInput label={action === "Adjustment" ? "Cuánto hay en realidad" : "Cuánto sale"} unit={lot.unit} value={quantity} onChange={setQuantity} />
        {action === "Allocation" && (
          <Picker
            label="Quién recibe"
            placeholder="Elegir beneficiario"
            options={beneficiaries.data?.filter((b) => b.isActive).map((b) => ({ id: b.id, name: b.name })) ?? null}
            value={beneficiaryId}
            onChange={setBeneficiaryId}
            create={{ label: "Agregar beneficiario", form: (typed, done) => <BeneficiaryForm typed={typed} done={done} reload={beneficiaries.reload} /> }}
          />
        )}
        {action === "Waste" && (
          <fieldset>
            <legend className="mb-2 text-[16px] font-semibold">Motivo</legend>
            <div className="grid grid-cols-2 gap-2">
              {wasteReasons.map((option) => (
                <label key={option} className="flex min-h-12 items-center gap-2 rounded-[10px] border-[1.5px] border-line px-3 text-[16px] has-checked:border-brand has-checked:bg-brand-wash has-checked:font-semibold">
                  <input type="radio" name="reason" className="size-5 accent-brand" checked={reason === option} onChange={() => setReason(option)} />
                  {option}
                </label>
              ))}
            </div>
            {reason === "Otro" && <input autoFocus className="field mt-3" aria-label="Cuál fue el motivo" placeholder="Cuál fue el motivo" maxLength={500} value={other} onChange={(e) => setOther(e.target.value)} />}
          </fieldset>
        )}
        {error && <Notice tone="error">{error}</Notice>}
        <Button type="submit" busy={busy} className="w-full">{sheetTitles[action]}</Button>
      </form>
    </Sheet>
  );
}

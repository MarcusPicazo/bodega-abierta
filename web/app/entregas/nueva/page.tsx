"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { Picker } from "@/components/Picker";
import { parseQuantity, QuantityInput } from "@/components/QuantityInput";
import { BeneficiaryForm, SlotForm } from "@/components/quick-forms";
import { Button, DayTag, Icon, Notice, PageTitle, Sheet } from "@/components/ui";
import { api } from "@/lib/api";
import { codeMessage, errorMessage } from "@/lib/errors";
import { expiryText, formatDateTime, formatQuantity } from "@/lib/format";
import { useBeneficiaries, useLoad, useLots, useOnline, useProducts } from "@/lib/hooks";
import type { Distribution, Evaluation, PickupSlot, Product } from "@/lib/types";

interface Line {
  product: Product;
  quantity: number;
}

export default function NewDelivery() {
  const router = useRouter();
  const online = useOnline();
  const beneficiaries = useBeneficiaries();
  const products = useProducts();
  const slots = useLoad<PickupSlot[]>("slots", () => api(`pickup-slots?from=${encodeURIComponent(new Date().toISOString())}`));
  const [beneficiaryId, setBeneficiaryId] = useState<string | null>(null);
  const [slotId, setSlotId] = useState<string | null>(null);
  const [lines, setLines] = useState<Line[]>([]);
  const [adding, setAdding] = useState(false);
  const [plan, setPlan] = useState<Evaluation | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const request = { beneficiaryId, pickupSlotId: slotId, lines: lines.map((l) => ({ productId: l.product.id, quantity: l.quantity, lotId: null })) };
  // Any change makes the reviewed plan old: it has to be reviewed again.
  const edit = <T,>(set: (value: T) => void) => (value: T) => {
    set(value);
    setPlan(null);
    setError(null);
  };
  const setAllLines = edit(setLines);

  async function run(work: () => Promise<void>) {
    setBusy(true);
    setError(null);
    try {
      await work();
    } catch (e) {
      setError(errorMessage(e));
    }
    setBusy(false);
  }

  const review = () => {
    if (!beneficiaryId) return setError("Elige quién recibe.");
    if (!slotId) return setError("Elige cuándo recogen.");
    if (lines.length === 0) return setError("Agrega al menos un producto.");
    return run(async () => setPlan(await api<Evaluation>("policies/evaluate", { method: "POST", body: { kind: "Distribution", ...request } })));
  };
  const create = () =>
    run(async () => {
      const created = await api<Distribution>("distributions", { method: "POST", body: request });
      router.replace(`/entregas/comprobante?id=${created.id}`);
    });

  const problems = plan?.violations.filter((v) => v.severity === "Error") ?? [];
  const warnings = plan?.violations.filter((v) => v.severity === "Warning") ?? [];

  return (
    <>
      <PageTitle back={{ href: "/entregas", label: "Entregas" }}>Programar entrega</PageTitle>
      <div className="space-y-6">
        {!online && <Notice tone="warn">Para programar hace falta conexión, porque se apartan lotes que otros también ven. Para entregar algo ahora mismo, abre el lote en Inventario.</Notice>}
        <Picker
          label="Quién recibe"
          placeholder="Elegir beneficiario"
          options={beneficiaries.data?.filter((b) => b.isActive).map((b) => ({ id: b.id, name: b.name })) ?? null}
          value={beneficiaryId}
          onChange={edit(setBeneficiaryId)}
          create={{ label: "Agregar beneficiario", form: (typed, done) => <BeneficiaryForm typed={typed} done={done} reload={beneficiaries.reload} /> }}
        />
        <Picker
          label="Cuándo recogen"
          placeholder="Elegir horario"
          options={slots.data?.map((s) => ({ id: s.id, name: formatDateTime(s.startsAt), detail: s.reservedCount >= s.capacity ? "Lleno" : `Quedan ${s.capacity - s.reservedCount}` })) ?? null}
          value={slotId}
          onChange={edit(setSlotId)}
          create={{ label: "Agregar horario", form: (_, done) => <SlotForm done={done} reload={slots.reload} /> }}
        />
        <section aria-labelledby="lleva">
          <h2 id="lleva" className="mb-2 text-[16px] font-semibold">Qué se llevan</h2>
          <ul className="divide-y divide-line">
            {lines.map((line) => (
              <li key={line.product.id} className="flex min-h-[56px] items-center justify-between gap-3">
                <span className="text-[17px] font-medium">{line.product.name}</span>
                <span className="flex items-center gap-1">
                  <span className="text-[17px] font-semibold">{formatQuantity(line.quantity, line.product.unit)}</span>
                  <button type="button" aria-label={`Quitar ${line.product.name}`} className="grid size-12 place-items-center text-quiet" onClick={() => setAllLines(lines.filter((l) => l !== line))}>
                    <Icon name="close" size={20} />
                  </button>
                </span>
              </li>
            ))}
          </ul>
          <Button tone="plain" className="mt-2 w-full" onClick={() => setAdding(true)}><Icon name="plus" size={20} /> {lines.length ? "Agregar otro producto" : "Agregar producto"}</Button>
        </section>

        {plan && (
          <section aria-labelledby="lotes">
            <h2 id="lotes" className="mb-1 text-[20px] font-bold">Saca estos lotes</h2>
            <p className="mb-3 text-[16px] text-quiet">Primero lo que caduca antes.</p>
            <ul className="space-y-2">
              {plan.allocation.map((a) => {
                const product = products.data?.find((p) => p.id === a.productId);
                return (
                  <li key={`${a.inventoryLotId}-${a.lineIndex}`} className="flex min-h-[72px] overflow-hidden rounded-xl border-[1.5px] border-line bg-white">
                    <DayTag expiresOn={a.expiresOn} />
                    <span className="flex flex-1 items-center justify-between gap-3 px-4">
                      <span>
                        <span className="block text-[17px] font-semibold leading-tight">{product?.name}</span>
                        <span className="text-[15px] text-quiet">{expiryText(a.expiresOn)}</span>
                      </span>
                      <span className="text-[17px] font-bold">{formatQuantity(a.quantity, product?.unit ?? "Kilogram")}</span>
                    </span>
                  </li>
                );
              })}
            </ul>
            <div className="mt-3 space-y-2">
              {problems.map((v, i) => <Notice key={i} tone="error">{withProduct(v.lineIndex, lines)}{codeMessage(v.code, v.message)}</Notice>)}
              {warnings.map((v, i) => <Notice key={i} tone="warn">{withProduct(v.lineIndex, lines)}{codeMessage(v.code, v.message)}</Notice>)}
            </div>
          </section>
        )}

        {error && <Notice tone="error">{error}</Notice>}
        {plan?.allowed ? (
          <Button className="w-full" busy={busy} disabled={!online} onClick={() => void create()}>Programar entrega</Button>
        ) : (
          <Button className="w-full" disabled={!online || busy} onClick={() => void review()}>{busy ? "Revisando…" : "Revisar lotes"}</Button>
        )}
      </div>

      {adding && (
        <ProductSheet
          taken={lines.map((l) => l.product.id)}
          onClose={() => setAdding(false)}
          onAdd={(line) => { setAllLines([...lines, line]); setAdding(false); }}
        />
      )}
    </>
  );
}

function withProduct(index: number | null, lines: Line[]): string {
  const name = index === null ? undefined : lines[index]?.product.name;
  return name ? `${name}: ` : "";
}

function ProductSheet({ taken, onClose, onAdd }: { taken: string[]; onClose: () => void; onAdd: (line: Line) => void }) {
  const products = useProducts();
  const lots = useLots();
  const [productId, setProductId] = useState<string | null>(null);
  const [quantity, setQuantity] = useState("");
  const [error, setError] = useState<string | null>(null);

  const stock = new Map<string, number>();
  for (const lot of lots.data ?? []) stock.set(lot.productId, (stock.get(lot.productId) ?? 0) + lot.quantityOnHand);
  const available = products.data?.filter((p) => !taken.includes(p.id) && (stock.get(p.id) ?? 0) > 0) ?? null;
  const product = products.data?.find((p) => p.id === productId);

  return (
    <Sheet title="Agregar producto" onClose={onClose}>
      <form
        className="space-y-5"
        onSubmit={(e) => {
          e.preventDefault();
          if (!product) return setError("Elige el producto.");
          const amount = parseQuantity(quantity, product.unit);
          if (amount === null) return setError(product.unit === "Unit" ? "Escribe cuántas piezas, en números enteros." : "Escribe cuántos kilos, con máximo tres decimales.");
          onAdd({ product, quantity: amount });
        }}
      >
        <Picker
          label="Producto"
          placeholder="Elegir producto"
          options={available?.map((p) => ({ id: p.id, name: p.name, detail: formatQuantity(stock.get(p.id) ?? 0, p.unit) })) ?? null}
          value={productId}
          onChange={setProductId}
        />
        {product && <QuantityInput unit={product.unit} value={quantity} onChange={setQuantity} />}
        {error && <Notice tone="error">{error}</Notice>}
        <Button type="submit" className="w-full">Agregar a la entrega</Button>
      </form>
    </Sheet>
  );
}

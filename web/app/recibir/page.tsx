"use client";

import { useState } from "react";
import { Picker } from "@/components/Picker";
import { parseQuantity, QuantityInput } from "@/components/QuantityInput";
import { DonorForm, LocationForm, ProductForm } from "@/components/quick-forms";
import { Button, ButtonLink, DayTag, Field, Icon, Notice, PageTitle, Sheet } from "@/components/ui";
import { addDays, expiryText, formatQuantity, localInstant, today } from "@/lib/format";
import { useDonors, useLocations, useProducts, useUser } from "@/lib/hooks";
import { submit } from "@/lib/outbox";
import type { Product } from "@/lib/types";

interface Line {
  key: string;
  product: Product;
  quantity: number;
  expiresOn: string | null;
  storageLocationId: string;
}

export default function Receive() {
  const user = useUser();
  const donors = useDonors();
  const locations = useLocations();
  const [donorId, setDonorId] = useState<string | null>(null);
  const [lines, setLines] = useState<Line[]>([]);
  const [notes, setNotes] = useState("");
  const [adding, setAdding] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<{ queued: boolean; summary: string } | null>(null);

  const donor = donors.data?.find((d) => d.id === donorId);

  async function save() {
    if (!donor) return setError("Elige quién dona.");
    if (lines.length === 0) return setError("Agrega al menos un producto.");
    setBusy(true);
    setError(null);
    const id = crypto.randomUUID();
    const kilos = lines.filter((l) => l.product.unit === "Kilogram").reduce((sum, l) => sum + l.quantity, 0);
    const pieces = lines.filter((l) => l.product.unit === "Unit").reduce((sum, l) => sum + l.quantity, 0);
    const summary = [kilos && formatQuantity(kilos, "Kilogram"), pieces && formatQuantity(pieces, "Unit")].filter(Boolean).join(" y ");
    const result = await submit({
      id,
      kind: "intake",
      label: `Donativo de ${donor.name}: ${summary}`,
      payload: {
        id,
        donorId: donor.id,
        receivedBy: user?.displayName ?? "Bodega",
        receivedAt: localInstant(),
        notes: notes.trim() || null,
        lines: lines.map(({ product, quantity, expiresOn, storageLocationId }) => ({ productId: product.id, storageLocationId, quantity, expiresOn })),
      },
    });
    setBusy(false);
    if (result.status === "failed") return setError(result.message);
    setDone({ queued: result.status === "queued", summary: `${summary} de ${donor.name}` });
  }

  if (done) {
    return (
      <>
        <PageTitle>Donativo recibido</PageTitle>
        <Notice tone="ok">{done.summary}. {done.queued ? "Quedó guardado en este celular y se sube solo cuando haya conexión." : "Ya está en el inventario."}</Notice>
        <div className="mt-5 grid gap-3">
          <Button onClick={() => { setDone(null); setDonorId(null); setLines([]); setNotes(""); }}>Recibir otro</Button>
          <ButtonLink href="/inventario" tone="plain">Ver inventario</ButtonLink>
        </div>
      </>
    );
  }

  return (
    <>
      <PageTitle>Recibir donativo</PageTitle>
      <div className="space-y-6">
        <Picker
          label="Quién dona"
          placeholder="Elegir donante"
          options={donors.data?.filter((d) => d.isActive).map((d) => ({ id: d.id, name: d.name })) ?? null}
          value={donorId}
          onChange={setDonorId}
          create={{ label: "Agregar donante", form: (typed, finish) => <DonorForm typed={typed} done={finish} reload={donors.reload} /> }}
        />

        <section aria-labelledby="que">
          <h2 id="que" className="mb-2 text-[16px] font-semibold">Qué llegó</h2>
          <ul className="space-y-2">
            {lines.map((line) => (
              <li key={line.key} className="flex min-h-[76px] overflow-hidden rounded-xl border-[1.5px] border-line bg-white">
                <DayTag expiresOn={line.expiresOn} />
                <span className="flex min-w-0 flex-1 items-center justify-between gap-2 py-2 pl-4 pr-1">
                  <span>
                    <span className="block text-[17px] font-semibold leading-tight">{line.product.name}</span>
                    <span className="block text-[15px] text-quiet">{formatQuantity(line.quantity, line.product.unit)}, {expiryText(line.expiresOn).toLowerCase()}</span>
                  </span>
                  <button type="button" aria-label={`Quitar ${line.product.name}`} onClick={() => setLines(lines.filter((l) => l.key !== line.key))} className="grid size-12 shrink-0 place-items-center text-quiet">
                    <Icon name="close" size={20} />
                  </button>
                </span>
              </li>
            ))}
          </ul>
          <Button tone="plain" className={`w-full ${lines.length ? "mt-2" : ""}`} onClick={() => setAdding(true)}>
            <Icon name="plus" size={20} /> {lines.length ? "Agregar otro producto" : "Agregar producto"}
          </Button>
        </section>

        <Field label="Nota (opcional)" hint="No escribas datos personales de nadie.">
          <input className="field" maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} />
        </Field>

        {error && <Notice tone="error">{error}</Notice>}
        <Button className="w-full" busy={busy} onClick={() => void save()}>Recibir donativo</Button>
      </div>

      {adding && (
        <LineSheet
          lastLocation={lines.at(-1)?.storageLocationId ?? locations.data?.[0]?.id ?? null}
          onClose={() => setAdding(false)}
          onAdd={(line) => { setLines([...lines, line]); setAdding(false); setError(null); }}
        />
      )}
    </>
  );
}

function LineSheet({ lastLocation, onClose, onAdd }: { lastLocation: string | null; onClose: () => void; onAdd: (line: Line) => void }) {
  const user = useUser();
  const products = useProducts();
  const locations = useLocations();
  const [productId, setProductId] = useState<string | null>(null);
  const [quantity, setQuantity] = useState("");
  const [expiresOn, setExpiresOn] = useState("");
  const [locationId, setLocationId] = useState(lastLocation);
  const [error, setError] = useState<string | null>(null);
  const product = products.data?.find((p) => p.id === productId);
  const day = today();

  function add(event: React.FormEvent) {
    event.preventDefault();
    if (!product) return setError("Elige el producto.");
    const amount = parseQuantity(quantity, product.unit);
    if (amount === null) return setError(product.unit === "Unit" ? "Escribe cuántas piezas, en números enteros." : "Escribe cuántos kilos, con máximo tres decimales.");
    if (product.isPerishable && !expiresOn) return setError("Este producto es perecedero: falta la fecha de caducidad.");
    if (expiresOn && expiresOn < day) return setError("Esa comida ya caducó; no se puede recibir.");
    if (!locationId) return setError("Elige dónde se guarda.");
    onAdd({ key: crypto.randomUUID(), product, quantity: amount, expiresOn: expiresOn || null, storageLocationId: locationId });
  }

  return (
    <Sheet title="Agregar producto" onClose={onClose}>
      <form onSubmit={add} className="space-y-5">
        <Picker
          label="Producto"
          placeholder="Elegir producto"
          options={products.data?.map((p) => ({ id: p.id, name: p.name, detail: p.unit === "Kilogram" ? "kg" : "piezas" })) ?? null}
          value={productId}
          onChange={setProductId}
          create={{ label: "Agregar producto nuevo", form: (typed, finish) => <ProductForm typed={typed} done={finish} reload={products.reload} /> }}
        />
        {product && (
          <>
            <QuantityInput unit={product.unit} value={quantity} onChange={setQuantity} />
            <div>
              <Field label={product.isPerishable ? "Caduca el" : "Caduca el (opcional)"}>
                <input className="field" type="date" min={day} value={expiresOn} onChange={(e) => setExpiresOn(e.target.value)} />
              </Field>
              <div className="mt-2 grid grid-cols-4 gap-2">
                {[["Hoy", 0], ["Mañana", 1], ["3 días", 3], ["1 semana", 7]].map(([text, days]) => (
                  <button key={text} type="button" onClick={() => setExpiresOn(addDays(day, Number(days)))} className="min-h-12 rounded-[10px] bg-brand-wash text-[15px] font-semibold text-brand-deep">
                    {text}
                  </button>
                ))}
              </div>
            </div>
            <Picker
              label="Dónde se guarda"
              placeholder="Elegir lugar"
              options={locations.data?.map((l) => ({ id: l.id, name: `${l.code}, ${l.name}` })) ?? null}
              value={locationId}
              onChange={setLocationId}
              create={user?.role === "Coordinator" ? { label: "Agregar lugar", form: (_, finish) => <LocationForm done={finish} reload={locations.reload} /> } : undefined}
            />
          </>
        )}
        {error && <Notice tone="error">{error}</Notice>}
        <Button type="submit" className="w-full">Agregar al donativo</Button>
      </form>
    </Sheet>
  );
}

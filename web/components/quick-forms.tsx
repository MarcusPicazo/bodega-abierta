"use client";

import { useState } from "react";
import { api } from "@/lib/api";
import { errorMessage } from "@/lib/errors";
import { addDays, beneficiaryTypeNames, categoryNames, donorTypeNames, storageTypeNames, today, toInstant } from "@/lib/format";
import type { Beneficiary, BeneficiaryType, Donor, DonorType, PickupSlot, Product, ProductCategory, StorageLocation, StorageType, Unit } from "@/lib/types";
import { Button, Field, Notice } from "./ui";

/** Catalog entries are shared by everyone, so adding one needs a connection (unlike captures). */
function useSave<T extends { id: string }>(path: string, done: (id: string) => void, reload: () => Promise<void>) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const save = async (body: unknown) => {
    setBusy(true);
    setError(null);
    try {
      const created = await api<T>(path, { method: "POST", body });
      await reload();
      done(created.id);
    } catch (e) {
      setError(errorMessage(e));
      setBusy(false);
    }
  };
  return { busy, error, save };
}

interface FormProps {
  typed?: string;
  done: (id: string) => void;
  reload: () => Promise<void>;
}

function Options({ names }: { names: Record<string, string> }) {
  return Object.entries(names).map(([value, name]) => (
    <option key={value} value={value}>
      {name}
    </option>
  ));
}

export function DonorForm({ typed = "", done, reload }: FormProps) {
  const [name, setName] = useState(typed);
  const [type, setType] = useState<DonorType>("Business");
  const [phone, setPhone] = useState("");
  const { busy, error, save } = useSave<Donor>("donors", done, reload);
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void save({ name, type, email: null, phone: phone || null }); }}>
      <Field label="Nombre"><input className="field" required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} /></Field>
      <Field label="Tipo"><select className="field" value={type} onChange={(e) => setType(e.target.value as DonorType)}><Options names={donorTypeNames} /></select></Field>
      <Field label="Teléfono (opcional)" hint="Guárdalo solo si lo van a usar."><input className="field" type="tel" maxLength={32} value={phone} onChange={(e) => setPhone(e.target.value)} /></Field>
      {error && <Notice tone="error">{error}</Notice>}
      <Button type="submit" busy={busy} className="w-full">Agregar donante</Button>
    </form>
  );
}

export function ProductForm({ typed = "", done, reload }: FormProps) {
  const [name, setName] = useState(typed);
  const [category, setCategory] = useState<ProductCategory>("Grains");
  const [unit, setUnit] = useState<Unit>("Kilogram");
  const [isPerishable, setPerishable] = useState(true);
  const { busy, error, save } = useSave<Product>("products", done, reload);
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void save({ name, category, unit, isPerishable }); }}>
      <Field label="Nombre" hint="Como lo dicen en la bodega: “Leche entera 1 L”."><input className="field" required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} /></Field>
      <Field label="Categoría"><select className="field" value={category} onChange={(e) => setCategory(e.target.value as ProductCategory)}><Options names={categoryNames} /></select></Field>
      <Field label="Se mide en"><select className="field" value={unit} onChange={(e) => setUnit(e.target.value as Unit)}><option value="Kilogram">Kilos</option><option value="Unit">Piezas</option></select></Field>
      <label className="flex min-h-12 items-center gap-3 text-[17px]">
        <input type="checkbox" className="size-6 accent-brand" checked={isPerishable} onChange={(e) => setPerishable(e.target.checked)} /> Tiene fecha de caducidad
      </label>
      {error && <Notice tone="error">{error}</Notice>}
      <Button type="submit" busy={busy} className="w-full">Agregar producto</Button>
    </form>
  );
}

export function LocationForm({ done, reload }: FormProps) {
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [storageType, setType] = useState<StorageType>("Dry");
  const { busy, error, save } = useSave<StorageLocation>("storage-locations", done, reload);
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void save({ code, name, storageType }); }}>
      <Field label="Clave" hint="La que está escrita en el anaquel: A-01."><input className="field" required maxLength={32} value={code} onChange={(e) => setCode(e.target.value)} /></Field>
      <Field label="Nombre"><input className="field" required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} /></Field>
      <Field label="Tipo"><select className="field" value={storageType} onChange={(e) => setType(e.target.value as StorageType)}><Options names={storageTypeNames} /></select></Field>
      {error && <Notice tone="error">{error}</Notice>}
      <Button type="submit" busy={busy} className="w-full">Agregar lugar</Button>
    </form>
  );
}

export function BeneficiaryForm({ typed = "", done, reload }: FormProps) {
  const [name, setName] = useState(typed);
  const [type, setType] = useState<BeneficiaryType>("Household");
  const { busy, error, save } = useSave<Beneficiary>("beneficiaries", done, reload);
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void save({ name, type, phone: null }); }}>
      <Field label="Nombre" hint="Lo mínimo para reconocerlos: “Familia López” basta."><input className="field" required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} /></Field>
      <Field label="Tipo"><select className="field" value={type} onChange={(e) => setType(e.target.value as BeneficiaryType)}><Options names={beneficiaryTypeNames} /></select></Field>
      {error && <Notice tone="error">{error}</Notice>}
      <Button type="submit" busy={busy} className="w-full">Agregar beneficiario</Button>
    </form>
  );
}

export function SlotForm({ done, reload }: FormProps) {
  const [date, setDate] = useState(addDays(today(), 1));
  const [from, setFrom] = useState("10:00");
  const [to, setTo] = useState("12:00");
  const [capacity, setCapacity] = useState("10");
  const { busy, error, save } = useSave<PickupSlot>("pickup-slots", done, reload);
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void save({ startsAt: toInstant(date, from), endsAt: toInstant(date, to), capacity: Number(capacity) }); }}>
      <Field label="Día"><input className="field" type="date" required min={today()} value={date} onChange={(e) => setDate(e.target.value)} /></Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Desde"><input className="field" type="time" required value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="Hasta"><input className="field" type="time" required value={to} onChange={(e) => setTo(e.target.value)} /></Field>
      </div>
      <Field label="Cuántas entregas caben"><input className="field" type="number" inputMode="numeric" required min={1} max={500} value={capacity} onChange={(e) => setCapacity(e.target.value)} /></Field>
      {error && <Notice tone="error">{error}</Notice>}
      <Button type="submit" busy={busy} className="w-full">Agregar horario</Button>
    </form>
  );
}

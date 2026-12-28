"use client";

import { useState } from "react";
import { Picker } from "@/components/Picker";
import { LocationForm } from "@/components/quick-forms";
import { Button, Field, Icon, LoadState, Notice, PageTitle, Sheet } from "@/components/ui";
import { api } from "@/lib/api";
import { errorMessage } from "@/lib/errors";
import { roleNames, storageTypeNames } from "@/lib/format";
import { useDonors, useLoad, useLocations } from "@/lib/hooks";
import type { Role, User } from "@/lib/types";

export default function Team() {
  const users = useLoad<User[]>("users", () => api("users"));
  const locations = useLocations();
  const [sheet, setSheet] = useState<"user" | "location" | null>(null);

  return (
    <>
      <PageTitle back={{ href: "/mas", label: "Más" }}>Equipo y cuentas</PageTitle>
      <LoadState of={users} />
      <ul className="divide-y divide-line border-y border-line">
        {users.data?.map((user) => (
          <li key={user.id} className="flex min-h-[64px] items-center justify-between gap-3 py-2">
            <span className="min-w-0">
              <span className="block text-[17px] font-medium">{user.displayName}</span>
              <span className="block truncate text-[15px] text-quiet">{user.email}</span>
            </span>
            <span className="shrink-0 text-[15px] text-quiet">{user.isActive ? roleNames[user.role] : "Cerrada"}</span>
          </li>
        ))}
      </ul>
      <Button className="mt-4 w-full" onClick={() => setSheet("user")}><Icon name="plus" size={20} /> Crear cuenta</Button>

      <h2 className="mb-2 mt-10 text-[20px] font-bold">Lugares de la bodega</h2>
      <LoadState of={locations} />
      <ul className="divide-y divide-line border-y border-line">
        {locations.data?.map((l) => (
          <li key={l.id} className="flex min-h-[52px] items-center justify-between gap-3 text-[17px]"><span><strong>{l.code}</strong> {l.name}</span><span className="text-[15px] text-quiet">{storageTypeNames[l.storageType]}</span></li>
        ))}
      </ul>
      <Button tone="plain" className="mt-4 w-full" onClick={() => setSheet("location")}><Icon name="plus" size={20} /> Agregar lugar</Button>

      {sheet === "location" && <Sheet title="Agregar lugar" onClose={() => setSheet(null)}><LocationForm done={() => setSheet(null)} reload={locations.reload} /></Sheet>}
      {sheet === "user" && <Sheet title="Crear cuenta" onClose={() => setSheet(null)}><UserForm done={() => { setSheet(null); void users.reload(); }} /></Sheet>}
    </>
  );
}

function UserForm({ done }: { done: () => void }) {
  const donors = useDonors();
  const [displayName, setName] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [role, setRole] = useState<Role>("Warehouse");
  const [donorId, setDonorId] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function save(event: React.FormEvent) {
    event.preventDefault();
    if (role === "Donor" && !donorId) return setError("Elige de qué donante es la cuenta.");
    setBusy(true);
    setError(null);
    try {
      await api("users", { method: "POST", body: { displayName, email, password, role, donorId: role === "Donor" ? donorId : null } });
      done();
    } catch (e) {
      setError(errorMessage(e));
      setBusy(false);
    }
  }

  return (
    <form className="space-y-4" onSubmit={save}>
      <Field label="Nombre"><input className="field" required maxLength={200} autoComplete="off" value={displayName} onChange={(e) => setName(e.target.value)} /></Field>
      <Field label="Correo"><input className="field" type="email" required maxLength={256} autoComplete="off" value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
      <Field label="Contraseña" hint="Mínimo 12 caracteres. Dásela en persona."><input className="field" type="text" required minLength={12} maxLength={128} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} /></Field>
      <Field label="Qué puede hacer">
        <select className="field" value={role} onChange={(e) => setRole(e.target.value as Role)}>
          <option value="Warehouse">Bodega: recibir, entregar y registrar merma</option>
          <option value="Coordinator">Coordinación: todo, y además aprobar y contar</option>
          <option value="Donor">Donante: ver solo sus donativos</option>
        </select>
      </Field>
      {role === "Donor" && <Picker label="De qué donante" placeholder="Elegir donante" options={donors.data?.filter((d) => d.isActive).map((d) => ({ id: d.id, name: d.name })) ?? null} value={donorId} onChange={setDonorId} />}
      {error && <Notice tone="error">{error}</Notice>}
      <Button type="submit" busy={busy} className="w-full">Crear cuenta</Button>
    </form>
  );
}

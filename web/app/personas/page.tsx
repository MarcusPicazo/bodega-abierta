"use client";

import { useState } from "react";
import { normalize } from "@/components/Picker";
import { Button, Empty, Field, LoadState, Notice, PageTitle, Sheet } from "@/components/ui";
import { api } from "@/lib/api";
import { download } from "@/lib/csv";
import { errorMessage } from "@/lib/errors";
import { today } from "@/lib/format";
import { useBeneficiaries, useDonors } from "@/lib/hooks";

type Kind = "donors" | "beneficiaries";
interface Person { id: string; name: string; version: string; isActive: boolean }

/** ARCO rights (docs/privacidad.md): give someone their data, or remove it. */
export default function People() {
  const [kind, setKind] = useState<Kind>("donors");
  const donors = useDonors();
  const beneficiaries = useBeneficiaries();
  const list = kind === "donors" ? donors : beneficiaries;
  const [text, setText] = useState("");
  const [person, setPerson] = useState<Person | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const rows: Person[] = (list.data ?? []).filter((p) => normalize(p.name).includes(normalize(text)));

  return (
    <>
      <PageTitle back={{ href: "/mas", label: "Más" }}>Datos personales</PageTitle>
      <p className="mb-4 text-[16px] text-quiet">Cuando alguien pida ver o borrar sus datos, búscalo aquí. Antes, confirma que de verdad es esa persona.</p>
      <div className="mb-3 grid grid-cols-2 gap-2" role="group" aria-label="Qué personas ver">
        {([["donors", "Donantes"], ["beneficiaries", "Beneficiarios"]] as const).map(([value, label]) => (
          <button key={value} type="button" aria-pressed={kind === value} onClick={() => setKind(value)} className={`min-h-12 rounded-[10px] text-[16px] font-semibold ${kind === value ? "bg-brand text-white" : "bg-brand-wash text-brand-deep"}`}>{label}</button>
        ))}
      </div>
      <input className="field mb-3" type="search" aria-label="Buscar por nombre" placeholder="Buscar por nombre" value={text} onChange={(e) => setText(e.target.value)} />
      {message && <div className="mb-3"><Notice tone="ok">{message}</Notice></div>}
      <LoadState of={list} />
      {list.data && rows.length === 0 && <Empty title={text ? `Nada coincide con “${text}”` : "Todavía no hay nadie"} />}
      <ul className="divide-y divide-line">
        {rows.map((p) => (
          <li key={p.id}>
            <button type="button" onClick={() => { setMessage(null); setPerson(p); }} className="flex min-h-[56px] w-full items-center justify-between gap-3 text-left text-[17px] font-medium">
              {p.name}
              {!p.isActive && <span className="text-[15px] font-normal text-quiet">Inactivo</span>}
            </button>
          </li>
        ))}
      </ul>
      {person && <PersonSheet kind={kind} person={person} onClose={() => setPerson(null)} onRemoved={() => { setPerson(null); setMessage("Se borraron sus datos personales. Los kilos y las fechas se conservan sin su nombre."); void list.reload(); }} />}
    </>
  );
}

function PersonSheet({ kind, person, onClose, onRemoved }: { kind: Kind; person: Person; onClose: () => void; onRemoved: () => void }) {
  const [typed, setTyped] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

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

  return (
    <Sheet title={person.name} onClose={onClose}>
      <div className="space-y-6">
        <section>
          <h3 className="text-[18px] font-bold">Darle sus datos</h3>
          <p className="mb-3 mt-1 text-[16px] text-quiet">Descarga un archivo con todo lo que el banco guarda de esta persona.</p>
          <Button tone="plain" className="w-full" disabled={busy} onClick={() => void run(async () => download(`datos-personales-${today()}.json`, JSON.stringify(await api(`${kind}/${person.id}/personal-data`), null, 2), "application/json"))}>Descargar sus datos</Button>
        </section>
        <form className="space-y-3 border-t border-line pt-5" onSubmit={(e) => { e.preventDefault(); void run(async () => { await api(`${kind}/${person.id}/anonymize`, { method: "POST", version: person.version }); onRemoved(); }); }}>
          <h3 className="text-[18px] font-bold">Borrar sus datos</h3>
          <p className="text-[16px] text-quiet">Quita su nombre, sus datos de contacto y las notas de sus donativos. No se puede deshacer.</p>
          <Field label="Para confirmar, escribe BORRAR"><input className="field" autoComplete="off" value={typed} onChange={(e) => setTyped(e.target.value)} /></Field>
          <Button type="submit" tone="danger" className="w-full" busy={busy && typed === "BORRAR"} disabled={typed !== "BORRAR"}>Borrar sus datos</Button>
        </form>
        {error && <Notice tone="error">{error}</Notice>}
      </div>
    </Sheet>
  );
}

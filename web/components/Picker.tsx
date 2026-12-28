"use client";

import { useState } from "react";
import { Button, Icon, Notice, Sheet } from "./ui";

export interface Option {
  id: string;
  name: string;
  detail?: string;
}

interface Props {
  label: string;
  placeholder: string;
  options: Option[] | null;
  value: string | null;
  onChange: (id: string) => void;
  /** Form to add a missing one without leaving the capture; receives the text already typed. */
  create?: { label: string; form: (typed: string, done: (id: string) => void) => React.ReactNode };
}

/** Ignores accents and case: people type "jamon" and expect "Jamón". */
export function normalize(text: string): string {
  return text.normalize("NFD").replace(/\p{Diacritic}/gu, "").toLowerCase().trim();
}

export function Picker({ label, placeholder, options, value, onChange, create }: Props) {
  const [open, setOpen] = useState(false);
  const [creating, setCreating] = useState(false);
  const [text, setText] = useState("");
  const selected = options?.find((o) => o.id === value);
  const wanted = normalize(text);
  const matches = (options ?? []).filter((o) => normalize(o.name).includes(wanted));

  const close = () => {
    setOpen(false);
    setCreating(false);
    setText("");
  };
  const choose = (id: string) => {
    onChange(id);
    close();
  };

  return (
    <div>
      <span className="mb-1.5 block text-[16px] font-semibold">{label}</span>
      <button type="button" onClick={() => setOpen(true)} aria-label={`${label}: ${selected?.name ?? placeholder}`} className="field flex items-center justify-between gap-3 text-left">
        <span className={selected ? "font-medium" : "text-[#6f6a7d]"}>{selected?.name ?? placeholder}</span>
        <Icon name="next" size={20} />
      </button>

      {open && (
        <Sheet title={creating && create ? create.label : label} onClose={close}>
          {creating && create ? (
            create.form(text, choose)
          ) : (
            <>
              {(options?.length ?? 0) > 6 && (
                <input autoFocus className="field mb-3" type="search" aria-label="Buscar" placeholder="Buscar" value={text} onChange={(e) => setText(e.target.value)} />
              )}
              {options === null && <Notice tone="warn">Esta lista todavía no se ha guardado en el celular. Conéctate una vez para bajarla.</Notice>}
              {options !== null && matches.length === 0 && (
                <p className="py-3 text-[16px] text-quiet">{wanted ? `Nada coincide con “${text}”.` : "Todavía no hay ninguno."}</p>
              )}
              <ul className="divide-y divide-line">
                {matches.slice(0, 200).map((option) => (
                  <li key={option.id}>
                    <button
                      type="button"
                      onClick={() => choose(option.id)}
                      aria-pressed={option.id === value}
                      className={`flex min-h-[60px] w-full items-center justify-between gap-3 py-2 text-left text-[17px] ${option.id === value ? "font-semibold text-brand" : ""}`}
                    >
                      <span>{option.name}</span>
                      {option.detail && <span className="shrink-0 text-[15px] font-normal text-quiet">{option.detail}</span>}
                    </button>
                  </li>
                ))}
              </ul>
              {create && (
                <Button tone="plain" className="mt-4 w-full" onClick={() => setCreating(true)}>
                  <Icon name="plus" size={20} /> {create.label}
                </Button>
              )}
            </>
          )}
        </Sheet>
      )}
    </div>
  );
}

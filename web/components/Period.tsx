"use client";

import { addDays, today } from "@/lib/format";

export interface Range {
  from: string;
  to: string;
}

export function lastDays(days: number): Range {
  return { from: addDays(today(), 1 - days), to: today() };
}

export function thisYear(): Range {
  return { from: `${today().slice(0, 4)}-01-01`, to: today() };
}

export function Period({ value, onChange }: { value: Range; onChange: (range: Range) => void }) {
  const presets: [string, Range][] = [["7 días", lastDays(7)], ["30 días", lastDays(30)], ["Este año", thisYear()]];
  return (
    <div className="no-print space-y-2">
      <div className="grid grid-cols-3 gap-2">
        {presets.map(([text, range]) => {
          const active = range.from === value.from && range.to === value.to;
          return (
            <button key={text} type="button" aria-pressed={active} onClick={() => onChange(range)} className={`min-h-12 rounded-[10px] text-[16px] font-semibold ${active ? "bg-brand text-white" : "bg-brand-wash text-brand-deep"}`}>
              {text}
            </button>
          );
        })}
      </div>
      <div className="grid grid-cols-2 gap-2">
        <input className="field" type="date" aria-label="Desde" max={value.to} value={value.from} onChange={(e) => e.target.value && onChange({ ...value, from: e.target.value })} />
        <input className="field" type="date" aria-label="Hasta" min={value.from} value={value.to} onChange={(e) => e.target.value && onChange({ ...value, to: e.target.value })} />
      </div>
    </div>
  );
}

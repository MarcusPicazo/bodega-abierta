"use client";

import type { Unit } from "@/lib/types";

const shortcuts: Record<Unit, number[]> = { Kilogram: [1, 5, 10, 25], Unit: [1, 6, 12, 24] };

/** Reads "1.5" and "1,5". Returns null while the text is not a quantity the API would accept. */
export function parseQuantity(text: string, unit: Unit): number | null {
  const clean = text.trim().replace(",", ".");
  if (!(unit === "Kilogram" ? /^\d{1,9}(\.\d{1,3})?$/ : /^\d{1,9}$/).test(clean)) return null;
  const value = Number(clean);
  return value > 0 ? value : null;
}

export function QuantityInput({ label = "Cantidad", unit, value, onChange }: { label?: string; unit: Unit; value: string; onChange: (value: string) => void }) {
  const add = (amount: number) => {
    const current = parseQuantity(value, unit) ?? 0;
    onChange(String(Math.round((current + amount) * 1000) / 1000));
  };
  return (
    <div>
      <label className="block">
        <span className="mb-1.5 block text-[16px] font-semibold">{label}</span>
        <span className="relative block">
          <input
            className="field h-[72px] pr-24 text-[34px] font-bold tracking-[-0.02em]"
            inputMode={unit === "Kilogram" ? "decimal" : "numeric"}
            autoComplete="off"
            placeholder="0"
            value={value}
            onChange={(e) => onChange(e.target.value)}
          />
          <span className="pointer-events-none absolute inset-y-0 right-4 grid place-items-center text-[18px] font-medium text-quiet">
            {unit === "Kilogram" ? "kg" : "piezas"}
          </span>
        </span>
      </label>
      <div className="mt-2 grid grid-cols-4 gap-2">
        {shortcuts[unit].map((amount) => (
          <button key={amount} type="button" onClick={() => add(amount)} className="min-h-12 rounded-[10px] bg-brand-wash text-[17px] font-semibold text-brand-deep active:bg-[#dcd2fa]">
            +{amount}
          </button>
        ))}
      </div>
    </div>
  );
}

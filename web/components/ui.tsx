"use client";

import Link from "next/link";
import { useEffect, useRef } from "react";
import { daysUntil, expiryText, urgency, type Urgency } from "@/lib/format";
import type { Loaded } from "@/lib/hooks";

type ButtonProps = React.ButtonHTMLAttributes<HTMLButtonElement> & { tone?: "main" | "plain" | "danger"; busy?: boolean };

const tones = {
  main: "bg-brand text-white active:bg-brand-deep disabled:bg-[#b9acdf]",
  plain: "bg-white text-ink border-[1.5px] border-line active:bg-floor disabled:text-[#8a8598]",
  danger: "bg-now text-white active:bg-expired disabled:bg-[#d9a3a3]",
};
const buttonBase =
  "inline-flex min-h-[52px] items-center justify-center gap-2 rounded-[10px] px-5 text-[17px] font-semibold text-center leading-tight";

export function Button({ tone = "main", busy, className = "", children, disabled, type = "button", ...rest }: ButtonProps) {
  return (
    <button type={type} disabled={disabled || busy} aria-busy={busy} className={`${buttonBase} ${tones[tone]} ${className}`} {...rest}>
      {busy ? "Guardando…" : children}
    </button>
  );
}

export function ButtonLink({ href, tone = "main", className = "", children }: { href: string; tone?: "main" | "plain"; className?: string; children: React.ReactNode }) {
  return (
    <Link href={href} className={`${buttonBase} ${tones[tone]} ${className}`}>
      {children}
    </Link>
  );
}

export function PageTitle({ children, back }: { children: React.ReactNode; back?: { href: string; label: string } }) {
  return (
    <header className="mb-5">
      {back && (
        <Link href={back.href} className="no-print -ml-1 mb-1 inline-flex min-h-11 items-center gap-1 pr-3 text-[16px] font-medium text-brand">
          <Icon name="back" /> {back.label}
        </Link>
      )}
      <h1 className="text-[28px] font-bold leading-[1.15] tracking-[-0.02em] text-balance">{children}</h1>
    </header>
  );
}

export function Field({ label, hint, children }: { label: string; hint?: string; children: React.ReactNode }) {
  return (
    <label className="block">
      <span className="mb-1.5 block text-[16px] font-semibold">{label}</span>
      {children}
      {hint && <span className="mt-1.5 block text-[15px] text-quiet">{hint}</span>}
    </label>
  );
}

export function Notice({ tone = "info", children }: { tone?: "info" | "error" | "ok" | "warn"; children: React.ReactNode }) {
  const style = {
    info: "bg-brand-wash text-ink",
    ok: "bg-[#e6f4e8] text-[#1c5529]",
    warn: "bg-[#fdeedd] text-[#7a3800]",
    error: "bg-[#fbe6e6] text-expired",
  }[tone];
  return (
    <div role={tone === "error" ? "alert" : "status"} className={`rounded-[10px] px-4 py-3 text-[16px] leading-snug ${style}`}>
      {children}
    </div>
  );
}

/** The one place that says "loading", "failed" or "this is a saved copy" for any list. */
export function LoadState({ of }: { of: Pick<Loaded<unknown>, "data" | "error" | "loading" | "stale" | "savedAt" | "reload"> }) {
  if (of.error) {
    return (
      <Notice tone="error">
        {of.error}{" "}
        <button type="button" onClick={() => void of.reload()} className="min-h-11 font-semibold underline underline-offset-2">
          Reintentar
        </button>
      </Notice>
    );
  }
  if (of.loading && of.data === null) return <p className="py-6 text-[16px] text-quiet">Cargando…</p>;
  if (of.stale && of.savedAt) {
    const time = new Intl.DateTimeFormat("es-MX", { weekday: "short", hour: "numeric", minute: "2-digit" }).format(of.savedAt);
    return <p className="mb-3 text-[15px] text-quiet">Copia guardada en este celular: {time}</p>;
  }
  return null;
}

export function Empty({ title, children }: { title: string; children?: React.ReactNode }) {
  return (
    <div className="rounded-xl border-[1.5px] border-dashed border-line bg-white px-5 py-7">
      <p className="text-[18px] font-semibold">{title}</p>
      {children && <div className="mt-1.5 text-[16px] text-quiet">{children}</div>}
    </div>
  );
}

const tagStyle: Record<Urgency, string> = {
  expired: "bg-expired text-white",
  now: "bg-now text-white",
  soon: "bg-soon text-white",
  later: "bg-later text-white",
  none: "bg-[#e7e4ee] text-quiet",
};

/**
 * The crate label: how many days this food has left, big enough to read from two steps away. It is the
 * question the warehouse asks all day, so it leads every row of stock. The number carries the meaning; the
 * color only repeats it.
 */
export function DayTag({ expiresOn, size = "row" }: { expiresOn: string | null; size?: "row" | "page" }) {
  const level = urgency(expiresOn);
  const days = expiresOn ? daysUntil(expiresOn) : null;
  const text = expiryText(expiresOn);
  const big = size === "page";
  return (
    <div
      role="img"
      aria-label={text}
      className={`flex shrink-0 flex-col items-center justify-center ${tagStyle[level]} ${big ? "h-[112px] w-[112px] rounded-xl" : "w-[68px] self-stretch py-2"}`}
    >
      {days === null ? (
        <span className={`px-1 text-center font-semibold leading-tight ${big ? "text-[17px]" : "text-[13px]"}`}>Sin fecha</span>
      ) : days < 0 ? (
        <span className={`px-1 text-center font-bold leading-tight ${big ? "text-[20px]" : "text-[14px]"}`}>Caducó</span>
      ) : days === 0 ? (
        <span className={`font-extrabold leading-none ${big ? "text-[36px]" : "text-[22px]"}`}>Hoy</span>
      ) : (
        <>
          <span className={`font-extrabold leading-none tracking-[-0.04em] ${big ? "text-[54px]" : "text-[30px]"}`}>{days > 999 ? "999" : days}</span>
          <span className={`mt-0.5 font-medium leading-none ${big ? "text-[17px]" : "text-[13px]"}`}>{days === 1 ? "día" : "días"}</span>
        </>
      )}
    </div>
  );
}

/** Bottom sheet: actions stay within thumb reach. Native dialog gives focus trapping and Escape. */
export function Sheet({ title, onClose, children }: { title: string; onClose: () => void; children: React.ReactNode }) {
  const ref = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const dialog = ref.current;
    if (dialog && !dialog.open) dialog.showModal();
  }, []);
  return (
    <dialog
      ref={ref}
      aria-label={title}
      onClose={onClose}
      onClick={(e) => e.target === ref.current && ref.current.close()}
      className="m-0 mt-auto max-h-[92dvh] w-full max-w-none overflow-hidden rounded-t-2xl bg-white p-0 text-ink sm:m-auto sm:max-w-[520px] sm:rounded-2xl"
    >
      <div className="flex max-h-[92dvh] flex-col">
        <div className="flex items-center justify-between gap-3 border-b border-line py-2 pl-5 pr-2">
          <h2 className="text-[20px] font-bold leading-tight">{title}</h2>
          <button type="button" aria-label="Cerrar" onClick={() => ref.current?.close()} className="grid size-12 place-items-center rounded-full text-quiet">
            <Icon name="close" />
          </button>
        </div>
        <div className="overflow-y-auto px-5 pb-[max(20px,env(safe-area-inset-bottom))] pt-4">{children}</div>
      </div>
    </dialog>
  );
}

const paths = {
  home: "M3 11.5 12 4l9 7.5M5.5 10v9.5h13V10",
  stock: "M3.5 8 12 3.5 20.5 8v8L12 20.5 3.5 16V8Zm0 0L12 12.5 20.5 8M12 12.5v8",
  receive: "M12 4v11m0 0 4.5-4.5M12 15l-4.5-4.5M4 19.5h16",
  deliver: "M2.5 6.5h11v10h-11zM13.5 10h4l3.5 3.5v3h-7.5M6.5 19a1.75 1.75 0 1 0 0-3.5 1.75 1.75 0 0 0 0 3.5Zm10.5 0a1.75 1.75 0 1 0 0-3.5 1.75 1.75 0 0 0 0 3.5Z",
  more: "M4 7h16M4 12h16M4 17h16",
  back: "m14.5 5.5-6.5 6.5 6.5 6.5",
  next: "m9.5 5.5 6.5 6.5-6.5 6.5",
  close: "m6 6 12 12M18 6 6 18",
  plus: "M12 5v14M5 12h14",
} as const;

export function Icon({ name, size = 24 }: { name: keyof typeof paths; size?: number }) {
  return (
    <svg aria-hidden width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.9} strokeLinecap="round" strokeLinejoin="round" className="shrink-0">
      <path d={paths[name]} />
    </svg>
  );
}

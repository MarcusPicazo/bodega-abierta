"use client";

import { useState } from "react";
import { Button, Empty, Notice, PageTitle } from "@/components/ui";
import { formatDateTime } from "@/lib/format";
import { useOnline, useOutbox } from "@/lib/hooks";
import { discard, flush, retry } from "@/lib/outbox";

export default function Pending() {
  const { items } = useOutbox();
  const online = useOnline();
  const [busy, setBusy] = useState(false);
  const [confirming, setConfirming] = useState<string | null>(null);

  return (
    <>
      <PageTitle back={{ href: "/mas", label: "Más" }}>Por subir</PageTitle>
      {items.length === 0 ? (
        <Empty title="Todo está subido"><p>Lo que registres sin conexión aparece aquí hasta que llegue al servidor.</p></Empty>
      ) : (
        <>
          <Button className="w-full" disabled={!online || busy} onClick={() => { setBusy(true); void flush().finally(() => setBusy(false)); }}>
            {busy ? "Subiendo…" : online ? "Subir ahora" : "Sin conexión"}
          </Button>
          <ul className="mt-4 divide-y divide-line border-y border-line">
            {items.map((item) => (
              <li key={item.id} className="py-4">
                <p className="text-[17px] font-medium">{item.label}</p>
                <p className="text-[15px] text-quiet">{formatDateTime(new Date(item.createdAt).toISOString())}</p>
                {item.state === "failed" && (
                  <div className="mt-2 space-y-2">
                    <Notice tone="error">{item.error}</Notice>
                    <div className="grid grid-cols-2 gap-2">
                      <Button tone="plain" onClick={() => void retry(item.id)}>Reintentar</Button>
                      <Button tone={confirming === item.id ? "danger" : "plain"} onClick={() => (confirming === item.id ? void discard(item.id) : setConfirming(item.id))}>
                        {confirming === item.id ? "Sí, descartar" : "Descartar"}
                      </Button>
                    </div>
                  </div>
                )}
              </li>
            ))}
          </ul>
        </>
      )}
    </>
  );
}

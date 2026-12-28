"use client";

import Link from "next/link";
import { useState } from "react";
import { Button, Icon, PageTitle, Sheet } from "@/components/ui";
import { clearCache } from "@/lib/db";
import { roleNames } from "@/lib/format";
import { useOutbox, useUser } from "@/lib/hooks";
import { logout } from "@/lib/session";

export default function More() {
  const user = useUser();
  const { items } = useOutbox();
  const [leaving, setLeaving] = useState(false);
  if (!user) return null;
  const coordinator = user.role === "Coordinator";

  const links = [
    ...(coordinator ? [{ href: "/panel", text: "Panel e impacto" }] : []),
    { href: "/reglas", text: "Reglas de la bodega" },
    ...(coordinator ? [{ href: "/personas", text: "Datos personales" }, { href: "/equipo", text: "Equipo y cuentas" }] : []),
    { href: "/pendientes", text: "Por subir", detail: items.length ? String(items.length) : undefined },
  ];

  async function leave() {
    // Names of donors and beneficiaries do not stay on a phone nobody is signed in to.
    await clearCache();
    await logout();
  }

  return (
    <>
      <PageTitle>Más</PageTitle>
      <ul className="divide-y divide-line border-y border-line">
        {links.map((link) => (
          <li key={link.href}>
            <Link href={link.href} className="flex min-h-[60px] items-center justify-between gap-3 text-[18px] font-medium">
              {link.text}
              <span className="flex items-center gap-2 text-quiet">{"detail" in link && link.detail}<Icon name="next" size={20} /></span>
            </Link>
          </li>
        ))}
      </ul>
      <p className="mb-3 mt-8 text-[16px] text-quiet">Entraste como <strong className="text-ink">{user.displayName}</strong>, {roleNames[user.role].toLowerCase()}.</p>
      <Button tone="plain" className="w-full" onClick={() => (items.length ? setLeaving(true) : void leave())}>Salir</Button>
      {leaving && (
        <Sheet title="Hay registros sin subir" onClose={() => setLeaving(false)}>
          <p className="text-[17px]">Quedan {items.length} en este celular. No se borran, pero solo se suben cuando vuelvas a entrar con tu cuenta en este mismo celular.</p>
          <div className="mt-5 grid gap-3">
            <Button onClick={() => setLeaving(false)}>Quedarme</Button>
            <Button tone="plain" onClick={() => void leave()}>Salir de todos modos</Button>
          </div>
        </Sheet>
      )}
    </>
  );
}

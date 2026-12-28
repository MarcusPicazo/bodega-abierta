"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useEffect } from "react";
import { useOnline, useOutbox, useReady, useUser } from "@/lib/hooks";
import { flush } from "@/lib/outbox";
import { Icon } from "./ui";

const tabs = [
  { href: "/", label: "Inicio", icon: "home" },
  { href: "/inventario", label: "Inventario", icon: "stock" },
  { href: "/recibir", label: "Recibir", icon: "receive" },
  { href: "/entregas", label: "Entregas", icon: "deliver" },
  { href: "/mas", label: "Más", icon: "more" },
] as const;

const underMore = ["/mas", "/pendientes", "/panel", "/reglas", "/personas", "/equipo"];

export function AppShell({ children }: { children: React.ReactNode }) {
  const pathname = usePathname();
  const router = useRouter();
  const ready = useReady();
  const user = useUser();
  const signIn = pathname === "/entrar";
  const isDonor = user?.role === "Donor";

  useEffect(() => {
    if ("serviceWorker" in navigator && process.env.NODE_ENV === "production") {
      void navigator.serviceWorker.register("/sw.js").catch(() => {});
    }
  }, []);

  // Whatever this device still owes the server is sent on opening, on coming back and every minute.
  useEffect(() => {
    if (!user || isDonor) return;
    const send = () => void flush();
    const visible = () => document.visibilityState === "visible" && send();
    send();
    const timer = setInterval(send, 60_000);
    window.addEventListener("online", send);
    document.addEventListener("visibilitychange", visible);
    return () => {
      clearInterval(timer);
      window.removeEventListener("online", send);
      document.removeEventListener("visibilitychange", visible);
    };
  }, [user, isDonor]);

  const wrongPlace = ready && ((!user && !signIn) || (user && signIn) || (isDonor && pathname !== "/donante"));
  useEffect(() => {
    if (!wrongPlace) return;
    router.replace(!user ? "/entrar" : isDonor ? "/donante" : "/");
  }, [wrongPlace, user, isDonor, router]);

  if (!ready || wrongPlace) return <div className="min-h-dvh bg-floor" />;
  if (signIn) return <>{children}</>;

  return (
    <div className="lg:pl-[220px]">
      {!isDonor && <Nav pathname={pathname} />}
      <main className={`mx-auto max-w-[720px] px-4 pt-3 lg:pt-8 ${isDonor ? "pb-10" : "pb-[calc(96px+env(safe-area-inset-bottom))] lg:pb-10"}`}>
        {!isDonor && <SyncStatus />}
        {children}
      </main>
    </div>
  );
}

function Nav({ pathname }: { pathname: string }) {
  return (
    <nav
      aria-label="Principal"
      className="no-print fixed inset-x-0 bottom-0 z-10 border-t border-line bg-white pb-[env(safe-area-inset-bottom)] lg:inset-y-0 lg:right-auto lg:w-[220px] lg:border-r lg:border-t-0 lg:p-4"
    >
      <p className="mb-6 mt-2 hidden px-3 text-[20px] font-bold tracking-[-0.02em] text-brand lg:block">Bodega Abierta</p>
      <ul className="grid grid-cols-5 lg:grid-cols-1 lg:gap-1">
        {tabs.map((tab) => {
          const active = tab.href === "/" ? pathname === "/" : tab.href === "/mas" ? underMore.includes(pathname) : pathname.startsWith(tab.href);
          return (
            <li key={tab.href}>
              <Link
                href={tab.href}
                aria-current={active ? "page" : undefined}
                className={`flex min-h-[64px] flex-col items-center justify-center gap-1 text-[13px] lg:min-h-12 lg:flex-row lg:justify-start lg:gap-3 lg:rounded-[10px] lg:px-3 lg:text-[16px] ${active ? "font-semibold text-brand lg:bg-brand-wash" : "font-medium text-quiet"}`}
              >
                <Icon name={tab.icon} />
                {tab.label}
              </Link>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}

/** Silent when everything is fine; it only speaks up when something is waiting on this device. */
function SyncStatus() {
  const online = useOnline();
  const { items } = useOutbox();
  const failed = items.filter((i) => i.state === "failed").length;
  const pending = items.length - failed;
  if (online && items.length === 0) return null;

  const text = failed
    ? `${failed} ${failed === 1 ? "registro necesita" : "registros necesitan"} que lo revises`
    : !online
      ? pending
        ? `Sin conexión: ${pending} por subir`
        : "Sin conexión: puedes seguir trabajando"
      : `Subiendo ${pending} ${pending === 1 ? "registro" : "registros"}`;

  return (
    <Link
      href="/pendientes"
      role="status"
      className={`no-print mb-3 flex min-h-11 items-center justify-between rounded-[10px] px-4 text-[16px] font-medium ${failed ? "bg-[#fbe6e6] text-expired" : "bg-ink text-white"}`}
    >
      {text}
      <Icon name="next" size={20} />
    </Link>
  );
}

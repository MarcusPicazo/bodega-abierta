"use client";

import { useState } from "react";
import { Button, Field, Notice } from "@/components/ui";
import { errorMessage } from "@/lib/errors";
import { login } from "@/lib/session";

export default function SignIn() {
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(event: React.FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await login(email, password); // the shell moves on as soon as there is a user
    } catch (e) {
      setError(errorMessage(e));
      setBusy(false);
    }
  }

  return (
    <main className="flex min-h-dvh flex-col bg-brand sm:grid sm:place-items-center">
      <div className="flex-1 px-6 pb-8 pt-[max(56px,env(safe-area-inset-top))] sm:flex-none sm:w-full sm:max-w-[440px] sm:px-0">
        <h1 className="text-[44px] font-extrabold leading-[0.98] tracking-[-0.04em] text-white">
          Bodega
          <br />
          Abierta
        </h1>
        <p className="mt-4 max-w-[26ch] text-[18px] leading-snug text-[#e4dbff]">La comida que llega, la que urge sacar y la que ya se entregó.</p>
      </div>
      <form onSubmit={submit} className="space-y-4 rounded-t-2xl bg-white px-6 pb-[max(32px,env(safe-area-inset-bottom))] pt-7 sm:w-full sm:max-w-[440px] sm:rounded-2xl sm:pb-7">
        <Field label="Correo">
          <input className="field" type="email" required autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} />
        </Field>
        <Field label="Contraseña">
          <input className="field" type="password" required autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} />
        </Field>
        {error && <Notice tone="error">{error}</Notice>}
        <Button type="submit" className="w-full" disabled={busy}>{busy ? "Entrando…" : "Entrar"}</Button>
        <p className="text-[15px] text-quiet">¿No tienes cuenta o la olvidaste? Pídela a coordinación.</p>
      </form>
    </main>
  );
}

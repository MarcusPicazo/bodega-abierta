/** Every screen. All of them are static shells (ids travel in the query string), so they open offline. */
export const ROUTES = [
  "/",
  "/entrar",
  "/recibir",
  "/inventario",
  "/inventario/lote",
  "/entregas",
  "/entregas/nueva",
  "/entregas/comprobante",
  "/mas",
  "/pendientes",
  "/panel",
  "/reglas",
  "/personas",
  "/equipo",
  "/donante",
] as const;

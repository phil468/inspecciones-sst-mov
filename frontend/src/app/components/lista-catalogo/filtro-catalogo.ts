/** Filtro común de las listas de catálogos: búsqueda (sin distinguir tildes ni mayúsculas) y estado. */

export type FiltroEstado = 'activo' | 'inactivo' | 'todos';

export function normalizar(texto: unknown): string {
  return String(texto ?? '')
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .toLowerCase()
    .trim();
}

export function filtrarCatalogo<T>(
  items: T[],
  busqueda: string,
  campos: (x: T) => unknown[],
  estado: FiltroEstado = 'todos',
  esActivo: (x: T) => boolean = () => true,
): T[] {
  const q = normalizar(busqueda);
  return items.filter((x) => {
    if (estado === 'activo' && !esActivo(x)) return false;
    if (estado === 'inactivo' && esActivo(x)) return false;
    return !q || campos(x).some((c) => normalizar(c).includes(q));
  });
}

/** Activo en sus distintas formas (true/false, 1/0, '1'/'0'); sin dato cuenta como activo. */
export function estaActivo(valor: unknown): boolean {
  return valor === undefined || valor === null ? true : valor === true || valor === 1 || valor === '1';
}

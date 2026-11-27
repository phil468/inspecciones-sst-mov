import { EstadoResultado } from './inspeccion.model';

/**
 * Estados del hallazgo: Abierto o Cerrado (guardados) y Vencido (Abierto con la fecha límite ya
 * pasada en hora de Lima). Misma regla que EstadosHallazgo en la API.
 */
export type EstadoVisible = EstadoResultado | 'Vencido';

export const ESTADOS_HALLAZGO: EstadoResultado[] = ['Abierto', 'Cerrado'];

/** Convierte los estados anteriores (Pendiente, Ejecutado...) que puedan quedar en el dispositivo. */
export function normalizarEstado(estado: string | null | undefined): EstadoResultado {
  switch ((estado ?? '').trim().toLowerCase()) {
    case 'cerrado':
    case 'cerrada':
    case 'ejecutado':
    case 'cumplimiento':
    case 'buena práctica':
    case 'buena practica':
      return 'Cerrado';
    default:
      return 'Abierto';
  }
}

/** Fecha de hoy en Lima como AAAA-MM-DD. */
export function hoyLima(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Lima' }).format(new Date());
}

/** AAAA-MM-DD de una fecha sin hora que llega como "2026-11-25T00:00:00.000000Z" o "2026-11-25". */
export function soloFecha(valor: string | null | undefined): string | undefined {
  if (!valor) return undefined;
  const m = /^(\d{4}-\d{2}-\d{2})/.exec(valor);
  return m ? m[1] : undefined;
}

export function estadoVisible(r: { estado?: string | null; fecha_limite?: string | null }): EstadoVisible {
  const estado = normalizarEstado(r.estado);
  const limite = soloFecha(r.fecha_limite);
  return estado === 'Abierto' && limite && limite < hoyLima() ? 'Vencido' : estado;
}

export function colorEstado(estado: EstadoVisible | string): string {
  switch (estado) {
    case 'Cerrado':
      return 'success';
    case 'Vencido':
      return 'danger';
    default:
      return 'warning';
  }
}

/** dd/MM/aaaa de una fecha sin hora, sin pasar por zonas horarias. */
export function formatoDia(valor: string | null | undefined): string {
  const f = soloFecha(valor);
  if (!f) return '';
  const [a, m, d] = f.split('-');
  return `${d}/${m}/${a}`;
}

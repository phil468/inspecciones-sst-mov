/** Tipos del módulo de botiquines (formato SIG-FR-055). */

export type TipoBotiquin = 'fijo' | 'portatil';

export interface UltimaInspeccionBotiquin {
  id: number;
  anio: number;
  mes: number;
  conforme: boolean;
  fecha_inspeccion: string;
}

export interface Botiquin {
  id: number;
  codigo: string;
  tipo: TipoBotiquin;
  fundo_id: number | null;
  sede: string | null;
  area_id: number | null;
  area: string | null;
  ubicacion: string | null;
  placa: string | null;
  marca: string | null;
  tipo_vehiculo: string | null;
  observaciones: string | null;
  activo: boolean;
  descripcion: string;
  url_qr: string;
  ultima_inspeccion: UltimaInspeccionBotiquin | null;
}

export interface BotiquinInsumo {
  id: number;
  tipo: TipoBotiquin;
  nombre: string;
  minimo: number;
  unidad: string;
  presentacion: string | null;
  controla_vencimiento: boolean;
  orden: number;
  activo: boolean;
}

export const TIPOS_BOTIQUIN: Record<TipoBotiquin, string> = { fijo: 'Fijo', portatil: 'Portátil' };

export const MESES = [
  'Enero', 'Febrero', 'Marzo', 'Abril', 'Mayo', 'Junio',
  'Julio', 'Agosto', 'Setiembre', 'Octubre', 'Noviembre', 'Diciembre',
];

/** Año y mes actuales en Lima (las inspecciones son mensuales). */
export function mesActualLima(): { anio: number; mes: number } {
  const p: Record<string, string> = {};
  new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Lima', year: 'numeric', month: 'numeric' })
    .formatToParts(new Date())
    .forEach((x) => (p[x.type] = x.value));
  return { anio: Number(p['year']), mes: Number(p['month']) };
}

/** Mínimo legible: «20 pqts. · 10 cm x 10 cm». */
export function textoMinimo(i: Pick<BotiquinInsumo, 'minimo' | 'unidad' | 'presentacion'>): string {
  return [`${i.minimo} ${i.unidad}`, i.presentacion].filter(Boolean).join(' · ');
}

/** Primer mensaje de error de validación de la API (422) o el mensaje general. */
export function mensajeDeError(error: any, porDefecto: string): string {
  const errores = error?.error?.errors;
  if (errores && typeof errores === 'object') {
    const primero = Object.values(errores)[0] as any;
    if (Array.isArray(primero) && primero.length) return String(primero[0]);
  }
  return error?.message && !/^Error \d+/.test(error.message) ? error.message : porDefecto;
}

/** Hoy en Lima como AAAA-MM-DD (las fechas de vencimiento se comparan así). */
export function hoyLima(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Lima' }).format(new Date());
}

/** Suma meses a una fecha AAAA-MM-DD. */
export function sumarMeses(fecha: string, meses: number): string {
  const [a, m, d] = fecha.split('-').map(Number);
  const f = new Date(Date.UTC(a, m - 1 + meses, d));
  return f.toISOString().slice(0, 10);
}

export type EstadoInsumo = 'pendiente' | 'ok' | 'por-vencer' | 'falta' | 'vencido' | 'sin-fecha';

/**
 * Estado de un insumo durante la inspección, con la misma regla del servidor: no conforme si no
 * llega al mínimo o está vencido (fecha anterior a hoy). «Por vencer» (2 meses) solo avisa.
 */
export function estadoInsumo(
  insumo: Pick<BotiquinInsumo, 'minimo' | 'controla_vencimiento'>,
  cantidad: number | null,
  vence: string | null,
  hoy = hoyLima(),
): EstadoInsumo {
  if (cantidad === null || cantidad === undefined || (cantidad as any) === '') return 'pendiente';
  if (insumo.controla_vencimiento && cantidad > 0 && !vence) return 'sin-fecha';
  if (insumo.controla_vencimiento && vence && vence < hoy) return 'vencido';
  if (cantidad < insumo.minimo) return 'falta';
  if (insumo.controla_vencimiento && vence && vence <= sumarMeses(hoy, 2)) return 'por-vencer';
  return 'ok';
}

export const TEXTO_ESTADO: Record<EstadoInsumo, { texto: string; color: string }> = {
  pendiente: { texto: 'Por contar', color: 'medium' },
  ok: { texto: 'Cumple', color: 'success' },
  'por-vencer': { texto: 'Vence pronto', color: 'warning' },
  falta: { texto: 'Falta', color: 'danger' },
  vencido: { texto: 'Vencido', color: 'danger' },
  'sin-fecha': { texto: 'Falta la fecha', color: 'warning' },
};

/** «2026-12-31» → «31/12/2026». */
export function fechaCorta(fecha: string | null | undefined): string {
  return (fecha ?? '').slice(0, 10).split('-').reverse().join('/');
}

/** Fecha y hora de Lima legibles: «07/12/2026 14:30». */
export function fechaHoraLima(iso: string): string {
  const f = new Date(/[zZ]|[+-]\d\d:\d\d$/.test(iso) ? iso : iso + 'Z');
  return new Intl.DateTimeFormat('es-PE', {
    timeZone: 'America/Lima', day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit',
    hour12: false,
  }).format(f);
}

export type EstadoUso = 'pendiente' | 'validado' | 'rechazado';

export const ESTADOS_USO: Record<EstadoUso, { texto: string; color: string }> = {
  pendiente: { texto: 'Por validar', color: 'warning' },
  validado: { texto: 'Validado', color: 'success' },
  rechazado: { texto: 'Rechazado', color: 'danger' },
};

/** Uso de insumos registrado desde el QR. */
export interface UsoBotiquin {
  id: number;
  botiquin_id: number;
  codigo: string | null;
  botiquin_descripcion: string | null;
  persona: string;
  cargo: string | null;
  descripcion: string;
  estado: EstadoUso;
  created_at: string;
  validado_at: string | null;
  validado_por: string | null;
  motivo_rechazo: string | null;
  items: { nombre_insumo: string; cantidad: number }[];
}

export interface ResumenInspeccionBotiquin {
  id: number;
  local_id: string;
  botiquin_id: number;
  codigo: string;
  tipo: TipoBotiquin;
  descripcion: string;
  anio: number;
  mes: number;
  fecha_inspeccion: string;
  inspeccionado_por: string | null;
  conforme: boolean;
  faltantes: number;
  vencidos: number;
}

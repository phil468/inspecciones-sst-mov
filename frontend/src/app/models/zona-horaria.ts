/**
 * Zona horaria con la que se muestran y escriben las fechas en la app.
 *
 * En el servidor las fechas con hora (fecha de inspección, vigencia, creación...) se guardan en UTC
 * y llegan como "2026-11-27T17:51:40.000000Z". Aquí se muestran en la zona elegida (Perú, Colombia
 * o Chile) y lo que el usuario escribe en un ion-datetime (hora "de pared", sin zona) se convierte
 * a UTC antes de guardarlo. Las fechas sin hora (fecha límite) no pasan por zonas horarias.
 *
 * El Excel y los correos usan siempre la hora de Lima (los arma el servidor).
 */

export interface ZonaHoraria {
  id: string;
  pais: string;
  /** Código de país para la bandera. */
  codigo: 'PE' | 'CO' | 'CL';
}

export const ZONAS_HORARIAS: ZonaHoraria[] = [
  { id: 'America/Lima', pais: 'Perú', codigo: 'PE' },
  { id: 'America/Bogota', pais: 'Colombia', codigo: 'CO' },
  // Chile tiene horario de verano: Intl lo aplica según la fecha.
  { id: 'America/Santiago', pais: 'Chile', codigo: 'CL' },
];

const CLAVE = 'zona_horaria';
const PREDETERMINADA = ZONAS_HORARIAS[0];

function leerGuardada(): ZonaHoraria {
  try {
    const id = localStorage.getItem(CLAVE);
    return ZONAS_HORARIAS.find((z) => z.id === id) ?? PREDETERMINADA;
  } catch {
    return PREDETERMINADA;
  }
}

let actual: ZonaHoraria = leerGuardada();
const oyentes = new Set<(z: ZonaHoraria) => void>();

export function zonaActual(): ZonaHoraria {
  return actual;
}

export function cambiarZona(id: string): void {
  const zona = ZONAS_HORARIAS.find((z) => z.id === id);
  if (!zona || zona.id === actual.id) return;
  actual = zona;
  try {
    localStorage.setItem(CLAVE, zona.id);
  } catch {
    /* sin almacenamiento: dura hasta recargar */
  }
  oyentes.forEach((f) => f(zona));
}

/** Avisa cuando cambia la zona. Devuelve la función para dejar de escuchar. */
export function alCambiarZona(f: (z: ZonaHoraria) => void): () => void {
  oyentes.add(f);
  return () => oyentes.delete(f);
}

/** Texto ISO del servidor a Date. Sin zona ("2026-11-27T17:51:40") se toma como UTC. */
function aFecha(valor: string | Date | null | undefined): Date | null {
  if (!valor) return null;
  if (valor instanceof Date) return isNaN(valor.getTime()) ? null : valor;
  let texto = valor.trim().replace(' ', 'T');
  // Microsegundos (Carbon / .NET): JavaScript solo entiende milisegundos.
  texto = texto.replace(/(\.\d{3})\d+/, '$1');
  if (/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?$/.test(texto)) texto += 'Z';
  const d = new Date(texto);
  return isNaN(d.getTime()) ? null : d;
}

function partes(fecha: Date, zona: string): Record<string, string> {
  const p: Record<string, string> = {};
  new Intl.DateTimeFormat('en-CA', {
    timeZone: zona,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hour12: false,
  })
    .formatToParts(fecha)
    .forEach((x) => (p[x.type] = x.value));
  if (p['hour'] === '24') p['hour'] = '00';
  return p;
}

/** Diferencia (ms) entre la hora de pared de la zona y UTC en ese instante. */
function desfase(fecha: Date, zona: string): number {
  const p = partes(fecha, zona);
  const pared = Date.UTC(+p['year'], +p['month'] - 1, +p['day'], +p['hour'], +p['minute'], +p['second']);
  return pared - Math.floor(fecha.getTime() / 1000) * 1000;
}

/** "27/11/2026 12:51" en la zona elegida. */
export function formatoFechaHora(valor: string | Date | null | undefined, sinFecha = 'Sin fecha'): string {
  const fecha = aFecha(valor);
  if (!fecha) return sinFecha;
  const p = partes(fecha, actual.id);
  return `${p['day']}/${p['month']}/${p['year']} ${p['hour']}:${p['minute']}`;
}

/** "27/11/2026" en la zona elegida. */
export function formatoFecha(valor: string | Date | null | undefined, sinFecha = 'Sin fecha'): string {
  const fecha = aFecha(valor);
  if (!fecha) return sinFecha;
  const p = partes(fecha, actual.id);
  return `${p['day']}/${p['month']}/${p['year']}`;
}

/** Hora de pared en la zona elegida ("2026-11-27T12:51:40"), para un ion-datetime. */
export function aHoraLocal(valor: string | Date | null | undefined): string | undefined {
  const fecha = aFecha(valor);
  if (!fecha) return undefined;
  const p = partes(fecha, actual.id);
  return `${p['year']}-${p['month']}-${p['day']}T${p['hour']}:${p['minute']}:${p['second']}`;
}

/** Ahora, como hora de pared de la zona elegida. */
export function ahoraLocal(): string {
  return aHoraLocal(new Date())!;
}

/**
 * Lo que devuelve un ion-datetime (hora de pared de la zona elegida, sin zona) a ISO UTC.
 * Si el texto ya trae zona ("Z" o "-05:00"), solo se normaliza.
 */
export function aUtcIso(valor: string | null | undefined): string | undefined {
  if (!valor) return undefined;
  const texto = valor.trim();
  if (/(Z|[+-]\d{2}:?\d{2})$/i.test(texto)) {
    const d = new Date(texto.replace(/(\.\d{3})\d+/, '$1'));
    return isNaN(d.getTime()) ? undefined : d.toISOString();
  }
  const m = /^(\d{4})-(\d{2})-(\d{2})(?:T(\d{2}):(\d{2})(?::(\d{2}))?)?/.exec(texto);
  if (!m) return undefined;
  const pared = Date.UTC(+m[1], +m[2] - 1, +m[3], +(m[4] ?? 0), +(m[5] ?? 0), +(m[6] ?? 0));
  // Dos pasadas por si el desfase cambia justo en ese momento (horario de verano en Chile).
  let utc = pared - desfase(new Date(pared), actual.id);
  utc = pared - desfase(new Date(utc), actual.id);
  return new Date(utc).toISOString();
}

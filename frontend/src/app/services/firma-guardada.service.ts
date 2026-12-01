import { Injectable } from '@angular/core';
import { ApiService } from './api.service';

export interface MiFirma {
  /** El usuario tiene ficha de personal (sin ella no puede guardar firma). */
  vinculado: boolean;
  /** Su personal es inspector: se le pide registrar su firma. */
  es_inspector?: boolean;
  tiene: boolean;
  firma?: string | null;
  consentimiento_at?: string | null;
  version: string;
  texto: string;
}

/** Firma guardada de otra persona (solo para quien registra inspecciones). */
export interface FirmaPersona {
  personal_id: number;
  firma: string;
  consentimiento_at?: string | null;
  /** La guardó la persona desde su cuenta: solo ella puede cambiarla. */
  guardada_por_la_persona: boolean;
}

/** Firma aceptada sin conexión, pendiente de subir. personal_id null = la propia. */
interface FirmaPendiente {
  personal_id: number | null;
  firma: string;
  version: string;
  consentimiento_at: string;
}

const BASE = 'insst-mi-firma';
const ALMACEN = 'datos';
const CLAVE_PROPIA = 'firma';
const CLAVE_PERSONAS = 'personas';
const CLAVE_PENDIENTES = 'pendientes';

/**
 * Firmas guardadas con consentimiento (Ley 29733), pensadas para funcionar sin conexión:
 * - La propia y las de las personas que ya se usaron quedan en el teléfono CIFRADAS (AES-GCM 256,
 *   clave no exportable creada por el navegador), para reutilizarlas sin señal.
 * - Un consentimiento dado sin conexión queda pendiente y se sube al volver la señal (con la hora
 *   en que se aceptó).
 * Todo se borra del teléfono al cerrar sesión.
 */
@Injectable({ providedIn: 'root' })
export class FirmaGuardadaService {
  private enMemoria: MiFirma | null = null;
  /** Firmas de otras personas (null = no tiene). Se completa con la copia del teléfono. */
  private dePersonas = new Map<number, FirmaPersona | null>();
  private copiaPersonasCargada = false;
  private subiendo = false;

  constructor(private api: ApiService) {}

  /** Del servidor si hay conexión; si no, la copia del dispositivo. */
  async obtener(): Promise<MiFirma | null> {
    try {
      const r: any = await this.api.get('/mi-firma');
      const datos = r?.data as MiFirma;
      this.enMemoria = datos;
      if (datos?.tiene && datos.firma) await this.guardarCifrado(CLAVE_PROPIA, datos);
      else if (!(await this.pendientes()).some((p) => p.personal_id === null)) await this.borrarCifrado(CLAVE_PROPIA);
      void this.subirPendientes();
      return datos;
    } catch {
      return this.enMemoria ?? (await this.leerCifrado<MiFirma>(CLAVE_PROPIA));
    }
  }

  /** Guarda la firma propia; sin conexión queda pendiente y se usa desde el teléfono. */
  async guardar(firma: string, version: string): Promise<'guardada' | 'pendiente'> {
    try {
      await this.api.put('/mi-firma', { firma, consentimiento: true, version });
      await this.obtener();
      return 'guardada';
    } catch (e: any) {
      if (!this.esSinConexion(e)) throw e;
      await this.agregarPendiente({ personal_id: null, firma, version, consentimiento_at: new Date().toISOString() });
      const base = this.enMemoria ?? (await this.leerCifrado<MiFirma>(CLAVE_PROPIA));
      const local: MiFirma = { ...(base ?? { vinculado: true, texto: '', version }), tiene: true, firma, version };
      this.enMemoria = local;
      await this.guardarCifrado(CLAVE_PROPIA, local);
      return 'pendiente';
    }
  }

  async borrar(): Promise<void> {
    await this.api.delete('/mi-firma');
    this.enMemoria = null;
    await this.borrarCifrado(CLAVE_PROPIA);
    await this.escribirPendientes((await this.pendientes()).filter((p) => p.personal_id !== null));
  }

  /** Texto y versión del consentimiento vigente (también sin conexión, desde la copia). */
  async consentimiento(): Promise<{ texto: string; version: string } | null> {
    const datos = this.enMemoria ?? (await this.obtener());
    return datos?.texto ? { texto: datos.texto, version: datos.version } : null;
  }

  /** Firma guardada de una persona: del servidor si hay conexión; si no, de la copia del teléfono. */
  async dePersona(personalId: number): Promise<FirmaPersona | null> {
    await this.cargarCopiaPersonas();
    try {
      const r: any = await this.api.get(`/firmas-guardadas?ids=${personalId}`);
      const firma = ((r?.data ?? []) as FirmaPersona[]).find((f) => f.personal_id === personalId) ?? null;
      const pendiente = (await this.pendientes()).find((p) => p.personal_id === personalId);
      const final = firma ?? (pendiente ? { personal_id: personalId, firma: pendiente.firma, guardada_por_la_persona: false } : null);
      this.dePersonas.set(personalId, final);
      await this.guardarCopiaPersonas();
      return final;
    } catch {
      return this.dePersonas.get(personalId) ?? null;
    }
  }

  /** Guarda la firma de otra persona, que la acepta en ese momento. Sin conexión queda pendiente. */
  async guardarDePersona(personalId: number, firma: string, version: string): Promise<'guardada' | 'pendiente'> {
    let resultado: 'guardada' | 'pendiente' = 'guardada';
    try {
      await this.api.put(`/firmas-guardadas/${personalId}`, { firma, consentimiento: true, version });
    } catch (e: any) {
      if (!this.esSinConexion(e)) throw e;
      await this.agregarPendiente({ personal_id: personalId, firma, version, consentimiento_at: new Date().toISOString() });
      resultado = 'pendiente';
    }
    await this.cargarCopiaPersonas();
    this.dePersonas.set(personalId, { personal_id: personalId, firma, guardada_por_la_persona: false });
    await this.guardarCopiaPersonas();
    return resultado;
  }

  /** Sube los consentimientos aceptados sin conexión. Se llama al abrir la app y al recuperar la señal. */
  async subirPendientes(): Promise<void> {
    if (this.subiendo) return;
    this.subiendo = true;
    try {
      const pendientes = await this.pendientes();
      const quedan: FirmaPendiente[] = [];
      for (const p of pendientes) {
        const cuerpo = { firma: p.firma, consentimiento: true, version: p.version, consentimiento_at: p.consentimiento_at };
        try {
          if (p.personal_id === null) await this.api.put('/mi-firma', cuerpo);
          else await this.api.put(`/firmas-guardadas/${p.personal_id}`, cuerpo);
        } catch (e: any) {
          // Sin señal se reintenta luego; un rechazo (p. ej. la persona ya guardó la suya) se descarta.
          if (this.esSinConexion(e)) quedan.push(p);
        }
      }
      if (quedan.length !== pendientes.length) await this.escribirPendientes(quedan);
    } finally {
      this.subiendo = false;
    }
  }

  /** Al cerrar sesión: las firmas no quedan en el dispositivo. */
  async limpiar(): Promise<void> {
    this.enMemoria = null;
    this.dePersonas.clear();
    this.copiaPersonasCargada = false;
    await this.borrarCifrado(CLAVE_PROPIA);
    await this.borrarCifrado(CLAVE_PERSONAS);
    await this.borrarCifrado(CLAVE_PENDIENTES);
  }

  private esSinConexion(e: any): boolean {
    return !e?.status || e.status === 0 || e?.name === 'TimeoutError';
  }

  private async cargarCopiaPersonas(): Promise<void> {
    if (this.copiaPersonasCargada) return;
    this.copiaPersonasCargada = true;
    const copia = (await this.leerCifrado<FirmaPersona[]>(CLAVE_PERSONAS)) ?? [];
    for (const f of copia) if (!this.dePersonas.has(f.personal_id)) this.dePersonas.set(f.personal_id, f);
  }

  private async guardarCopiaPersonas(): Promise<void> {
    const lista = [...this.dePersonas.values()].filter((f): f is FirmaPersona => !!f);
    // Solo las últimas 200 personas usadas.
    await this.guardarCifrado(CLAVE_PERSONAS, lista.slice(-200));
  }

  private async pendientes(): Promise<FirmaPendiente[]> {
    return (await this.leerCifrado<FirmaPendiente[]>(CLAVE_PENDIENTES)) ?? [];
  }

  private async agregarPendiente(p: FirmaPendiente): Promise<void> {
    const lista = (await this.pendientes()).filter((x) => x.personal_id !== p.personal_id);
    lista.push(p);
    await this.escribirPendientes(lista);
  }

  private async escribirPendientes(lista: FirmaPendiente[]): Promise<void> {
    if (lista.length === 0) await this.borrarCifrado(CLAVE_PENDIENTES);
    else await this.guardarCifrado(CLAVE_PENDIENTES, lista);
  }

  // ------------------------------------------------------------ copia cifrada

  private get disponible(): boolean {
    return typeof indexedDB !== 'undefined' && typeof crypto !== 'undefined' && !!crypto.subtle && window.isSecureContext;
  }

  private abrir(): Promise<IDBDatabase> {
    return new Promise((ok, mal) => {
      const pedido = indexedDB.open(BASE, 1);
      pedido.onupgradeneeded = () => pedido.result.createObjectStore(ALMACEN);
      pedido.onsuccess = () => ok(pedido.result);
      pedido.onerror = () => mal(pedido.error);
    });
  }

  private async operar<T>(modo: IDBTransactionMode, f: (s: IDBObjectStore) => IDBRequest<T>): Promise<T> {
    const db = await this.abrir();
    try {
      return await new Promise<T>((ok, mal) => {
        const pedido = f(db.transaction(ALMACEN, modo).objectStore(ALMACEN));
        pedido.onsuccess = () => ok(pedido.result);
        pedido.onerror = () => mal(pedido.error);
      });
    } finally {
      db.close();
    }
  }

  private async guardarCifrado(clave: string, datos: unknown): Promise<void> {
    if (!this.disponible) return;
    try {
      const llave = await crypto.subtle.generateKey({ name: 'AES-GCM', length: 256 }, false, ['encrypt', 'decrypt']);
      const iv = crypto.getRandomValues(new Uint8Array(12));
      const cifrado = await crypto.subtle.encrypt({ name: 'AES-GCM', iv }, llave, new TextEncoder().encode(JSON.stringify(datos)));
      await this.operar('readwrite', (s) => s.put({ clave: llave, iv, cifrado }, clave));
    } catch (e) {
      console.warn('No se pudo guardar la copia cifrada de firmas en el dispositivo', e);
    }
  }

  private async leerCifrado<T>(clave: string): Promise<T | null> {
    if (!this.disponible) return null;
    try {
      const g: any = await this.operar('readonly', (s) => s.get(clave));
      if (!g) return null;
      const plano = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: g.iv }, g.clave, g.cifrado);
      return JSON.parse(new TextDecoder().decode(plano)) as T;
    } catch {
      return null;
    }
  }

  private async borrarCifrado(clave: string): Promise<void> {
    if (!this.disponible) return;
    try {
      await this.operar('readwrite', (s) => s.delete(clave));
    } catch {
      /* nada que borrar */
    }
  }
}

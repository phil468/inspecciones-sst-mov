import { Injectable } from '@angular/core';
import { ApiService } from './api.service';

export interface MiFirma {
  /** El usuario tiene ficha de personal (sin ella no puede guardar firma). */
  vinculado: boolean;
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

const BASE = 'insst-mi-firma';
const ALMACEN = 'datos';

/**
 * Firma guardada del usuario (con su consentimiento). Se pide al servidor y se guarda una copia
 * CIFRADA (AES-GCM 256, clave no exportable creada por el navegador) para poder firmar sin
 * conexión. La copia se borra al cerrar sesión o al borrar la firma.
 */
@Injectable({ providedIn: 'root' })
export class FirmaGuardadaService {
  private enMemoria: MiFirma | null = null;
  /** Firmas de otras personas ya consultadas en esta sesión (null = no tiene). */
  private dePersonas = new Map<number, FirmaPersona | null>();

  constructor(private api: ApiService) {}

  /** Del servidor si hay conexión; si no, la copia del dispositivo. */
  async obtener(): Promise<MiFirma | null> {
    try {
      const r: any = await this.api.get('/mi-firma');
      const datos = r?.data as MiFirma;
      this.enMemoria = datos;
      if (datos?.tiene && datos.firma) await this.guardarCopia(datos);
      else await this.limpiarCopia();
      return datos;
    } catch {
      return this.enMemoria ?? (await this.leerCopia());
    }
  }

  async guardar(firma: string, version: string): Promise<void> {
    await this.api.put('/mi-firma', { firma, consentimiento: true, version });
    await this.obtener();
  }

  async borrar(): Promise<void> {
    await this.api.delete('/mi-firma');
    this.enMemoria = null;
    await this.limpiarCopia();
  }

  /** Texto y versión del consentimiento vigente. */
  async consentimiento(): Promise<{ texto: string; version: string } | null> {
    const datos = this.enMemoria ?? (await this.obtener());
    return datos?.texto ? { texto: datos.texto, version: datos.version } : null;
  }

  /** Firma guardada de una persona (necesita conexión; sin ella devuelve null). */
  async dePersona(personalId: number): Promise<FirmaPersona | null> {
    if (this.dePersonas.has(personalId)) return this.dePersonas.get(personalId)!;
    try {
      const r: any = await this.api.get(`/firmas-guardadas?ids=${personalId}`);
      const firma = ((r?.data ?? []) as FirmaPersona[]).find((f) => f.personal_id === personalId) ?? null;
      this.dePersonas.set(personalId, firma);
      return firma;
    } catch {
      return null;
    }
  }

  /** Guarda la firma de otra persona, que la acepta en ese momento. */
  async guardarDePersona(personalId: number, firma: string, version: string): Promise<void> {
    await this.api.put(`/firmas-guardadas/${personalId}`, { firma, consentimiento: true, version });
    this.dePersonas.set(personalId, { personal_id: personalId, firma, guardada_por_la_persona: false });
  }

  /** Al cerrar sesión: la firma no queda en el dispositivo. */
  async limpiar(): Promise<void> {
    this.enMemoria = null;
    this.dePersonas.clear();
    await this.limpiarCopia();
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

  private async guardarCopia(datos: MiFirma): Promise<void> {
    if (!this.disponible) return;
    try {
      const clave = await crypto.subtle.generateKey({ name: 'AES-GCM', length: 256 }, false, ['encrypt', 'decrypt']);
      const iv = crypto.getRandomValues(new Uint8Array(12));
      const cifrado = await crypto.subtle.encrypt(
        { name: 'AES-GCM', iv },
        clave,
        new TextEncoder().encode(JSON.stringify(datos)),
      );
      await this.operar('readwrite', (s) => s.put({ clave, iv, cifrado }, 'firma'));
    } catch (e) {
      console.warn('No se pudo guardar la copia de la firma en el dispositivo', e);
    }
  }

  private async leerCopia(): Promise<MiFirma | null> {
    if (!this.disponible) return null;
    try {
      const g: any = await this.operar('readonly', (s) => s.get('firma'));
      if (!g) return null;
      const plano = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: g.iv }, g.clave, g.cifrado);
      return JSON.parse(new TextDecoder().decode(plano));
    } catch {
      return null;
    }
  }

  private async limpiarCopia(): Promise<void> {
    if (!this.disponible) return;
    try {
      await this.operar('readwrite', (s) => s.delete('firma'));
    } catch {
      /* nada que borrar */
    }
  }
}

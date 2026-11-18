import { Injectable } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpHeaders, HttpParams } from '@angular/common/http';
import { firstValueFrom, timeout } from 'rxjs';
import Dexie, { Table } from 'dexie';
import { environment } from '../../environments/environment';
import { NetworkService } from './network.service';

/** Persona del directorio de la empresa (base general), tal como la entrega la API. */
export interface PersonaDirectorio {
  codigo: string | null;
  documento: string;
  apellido_paterno: string | null;
  apellido_materno: string | null;
  nombres: string | null;
  puesto: string | null;
  sede: string | null;
  area: string | null;
  correo: string | null;
  correo_personal: string | null;
}

export interface ResultadoDirectorio {
  personas: PersonaDirectorio[];
  /** 'api': consulta en línea. 'local': copia guardada en el dispositivo (sin conexión). */
  origen: 'api' | 'local' | 'ninguno';
  mensaje?: string;
}

/**
 * Sede, cargo o área del directorio frente a los catálogos de la app (POST directorio/catalogos).
 * estado: existe | inactivo | falta | creado | reactivado | sin_permiso | sin_empresa
 */
export interface DatoDeCatalogo {
  nombre: string;
  estado: 'existe' | 'inactivo' | 'falta' | 'creado' | 'reactivado' | 'sin_permiso' | 'sin_empresa';
  id: number | null;
  item: any | null;
}
export interface CatalogosDelDirectorio {
  sede: DatoDeCatalogo | null;
  cargo: DatoDeCatalogo | null;
  area: DatoDeCatalogo | null;
}

/** Permisos con los que la API entrega el directorio (tiene DNI y correos). */
export const PERMISOS_DIRECTORIO = [
  'personal.view',
  'personal.create',
  'personal.update',
  'inspecciones.create',
  'inspecciones.update',
];

interface PaqueteCifrado {
  id: 'actual';
  version: string;
  iv: Uint8Array;
  datos: ArrayBuffer;
  guardado_en: string;
}
interface ClaveGuardada {
  id: 'directorio';
  clave: CryptoKey;
}

/** Base aparte de la principal: no altera su esquema y se borra entera al cerrar sesión. */
class BaseDirectorio extends Dexie {
  paquetes!: Table<PaqueteCifrado, string>;
  claves!: Table<ClaveGuardada, string>;
  constructor() {
    super(`${environment.storage.dbName}_directorio`);
    this.version(1).stores({ paquetes: 'id', claves: 'id' });
  }
}

/** Minúsculas, sin tildes y con un solo espacio (igual que TextoBusqueda en la API). */
export function normalizarBusqueda(texto: string | null | undefined): string {
  return (texto ?? '')
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9ñ]+/g, ' ')
    .trim()
    .replace(/\s+/g, ' ');
}

function claveDocumento(documento: string | null | undefined): string {
  return normalizarBusqueda(documento).replace(/ /g, '').replace(/^0+/, '');
}

/**
 * Directorio de personal: en línea consulta la API; sin conexión, la copia del dispositivo.
 *
 * La copia se guarda CIFRADA (AES-GCM 256) en IndexedDB. La clave la crea el navegador, no se puede
 * exportar y se borra junto con la copia al cerrar sesión. Protege si alguien copia los datos del
 * navegador; no protege a un celular desbloqueado con la sesión abierta.
 * Sin HTTPS (por ejemplo, entrando por la IP interna) el navegador no ofrece cifrado: entonces no se
 * guarda ninguna copia y la búsqueda solo funciona en línea.
 */
@Injectable({ providedIn: 'root' })
export class DirectorioService {
  private readonly base = new BaseDirectorio();
  private memoria: { version: string; personas: PersonaDirectorio[]; indices: string[] } | null = null;
  private actualizando: Promise<void> | null = null;

  constructor(
    private http: HttpClient,
    private network: NetworkService,
  ) {}

  private get cifradoDisponible(): boolean {
    return typeof crypto !== 'undefined' && !!crypto.subtle && window.isSecureContext;
  }

  private cabeceras(extra: Record<string, string> = {}): HttpHeaders {
    const token = localStorage.getItem('auth_token');
    return new HttpHeaders({
      Accept: 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...extra,
    });
  }

  /** Busca por DNI o nombre, en cualquier orden. */
  async buscar(consulta: string, limite = 20): Promise<ResultadoDirectorio> {
    if (normalizarBusqueda(consulta).length < 2) return { personas: [], origen: 'ninguno' };

    if (this.network.isOnline) {
      try {
        const params = new HttpParams().set('q', consulta).set('limite', limite);
        const r = await firstValueFrom(
          this.http
            .get<{ data: PersonaDirectorio[] }>(`${environment.apiUrl}/directorio/personal`, {
              headers: this.cabeceras(),
              params,
            })
            .pipe(timeout(8000)),
        );
        return { personas: r.data ?? [], origen: 'api' };
      } catch (error) {
        const estado = (error as HttpErrorResponse)?.status;
        if (estado === 403) {
          return { personas: [], origen: 'ninguno', mensaje: 'No tienes permiso para consultar el directorio.' };
        }
        // Sin respuesta, 503 o tiempo agotado: se intenta con la copia local.
      }
    }

    const local = await this.cargarCopia();
    if (!local) {
      return {
        personas: [],
        origen: 'ninguno',
        mensaje: 'Sin conexión y sin copia del directorio en este dispositivo. Escribe los datos a mano.',
      };
    }
    return { personas: this.buscarEn(local, consulta, limite), origen: 'local' };
  }

  /**
   * Compara sede, puesto y área con los catálogos del servidor. Con crear = false solo informa qué
   * falta (para pedir confirmación); con crear = true crea lo que falta y reactiva lo desactivado.
   * Necesita conexión: lanza error si no hay.
   */
  async catalogos(datos: {
    empresa_id?: number | null;
    sede?: string | null;
    puesto?: string | null;
    area?: string | null;
    crear: boolean;
  }): Promise<CatalogosDelDirectorio> {
    const r = await firstValueFrom(
      this.http
        .post<{ data: CatalogosDelDirectorio }>(`${environment.apiUrl}/directorio/catalogos`, datos, {
          headers: this.cabeceras({ 'Content-Type': 'application/json' }),
        })
        .pipe(timeout(15000)),
    );
    return r.data;
  }

  /**
   * Registra en la app a una persona del directorio (para elegirla en una inspección). Crea su
   * cargo, área y sede si no existen. Si ya estaba registrada, la devuelve. Necesita conexión.
   */
  async registrar(documento: string, empresaId?: number | null): Promise<{
    estado: 'creado' | 'restaurado' | 'existente';
    personal: any;
    catalogos: CatalogosDelDirectorio | null;
  }> {
    const r = await firstValueFrom(
      this.http
        .post<{ data: any }>(
          `${environment.apiUrl}/directorio/registrar`,
          { documento, empresa_id: empresaId ?? null },
          { headers: this.cabeceras({ 'Content-Type': 'application/json' }) },
        )
        .pipe(timeout(20000)),
    );
    return r.data;
  }

  /**
   * Descarga el directorio para usarlo sin conexión, solo si cambió desde la última vez.
   * No lanza errores: si falla, se queda con la copia anterior.
   */
  actualizar(): Promise<void> {
    if (!this.actualizando) {
      this.actualizando = this.descargar().finally(() => (this.actualizando = null));
    }
    return this.actualizando;
  }

  private async descargar(): Promise<void> {
    if (!this.network.isOnline || !this.cifradoDisponible) return;
    try {
      const guardado = await this.base.paquetes.get('actual');
      const extra: Record<string, string> = guardado ? { 'If-None-Match': `"${guardado.version}"` } : {};
      const r = await firstValueFrom(
        this.http
          .get<{ version: string; personal: PersonaDirectorio[]; cesados: string[] }>(
            `${environment.apiUrl}/directorio/personal/paquete`,
            { headers: this.cabeceras(extra), observe: 'response' },
          )
          .pipe(timeout(60000)),
      );
      if (r.status === 304 || !r.body) return;
      await this.guardarCopia(r.body.version, r.body.personal ?? []);
    } catch (error) {
      const estado = (error as HttpErrorResponse)?.status;
      if (estado === 304) return; // sin cambios
      if (estado === 403) {
        await this.limpiar(); // ya no tiene permiso: no debe conservar la copia
        return;
      }
      console.warn('No se pudo actualizar el directorio de personal', estado ?? error);
    }
  }

  /** Borra la copia y su clave (al cerrar sesión). */
  async limpiar(): Promise<void> {
    this.memoria = null;
    try {
      await Promise.all([this.base.paquetes.clear(), this.base.claves.clear()]);
    } catch (error) {
      console.warn('No se pudo borrar la copia del directorio', error);
    }
  }

  async tieneCopiaLocal(): Promise<boolean> {
    return (await this.base.paquetes.count()) > 0;
  }

  // ----------------------------------------------------------------- copia cifrada

  private async clave(): Promise<CryptoKey> {
    const guardada = await this.base.claves.get('directorio');
    if (guardada) return guardada.clave;
    // extractable = false: el navegador la usa, pero nadie puede leerla ni copiarla.
    const clave = await crypto.subtle.generateKey({ name: 'AES-GCM', length: 256 }, false, ['encrypt', 'decrypt']);
    await this.base.claves.put({ id: 'directorio', clave });
    return clave;
  }

  private async guardarCopia(version: string, personas: PersonaDirectorio[]): Promise<void> {
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const datos = await crypto.subtle.encrypt(
      { name: 'AES-GCM', iv },
      await this.clave(),
      new TextEncoder().encode(JSON.stringify(personas)),
    );
    await this.base.paquetes.put({ id: 'actual', version, iv, datos, guardado_en: new Date().toISOString() });
    this.memoria = this.preparar(version, personas);
  }

  private async cargarCopia(): Promise<typeof this.memoria> {
    if (this.memoria) return this.memoria;
    if (!this.cifradoDisponible) return null;
    try {
      const guardado = await this.base.paquetes.get('actual');
      const clave = await this.base.claves.get('directorio');
      if (!guardado || !clave) return null;
      const plano = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: new Uint8Array(guardado.iv) }, clave.clave, guardado.datos);
      const personas = JSON.parse(new TextDecoder().decode(plano)) as PersonaDirectorio[];
      this.memoria = this.preparar(guardado.version, personas);
      return this.memoria;
    } catch (error) {
      console.warn('No se pudo leer la copia del directorio; se descartará', error);
      await this.limpiar();
      return null;
    }
  }

  private preparar(version: string, personas: PersonaDirectorio[]) {
    const indices = personas.map((p) =>
      normalizarBusqueda(
        `${p.documento} ${claveDocumento(p.documento)} ${p.apellido_paterno ?? ''} ${p.apellido_materno ?? ''} ${p.nombres ?? ''}`,
      ),
    );
    return { version, personas, indices };
  }

  /** Misma regla que la API: cada palabra debe estar, en cualquier orden; primero las exactas. */
  private buscarEn(datos: NonNullable<typeof this.memoria>, consulta: string, limite: number): PersonaDirectorio[] {
    const palabras = normalizarBusqueda(consulta).split(' ').filter(Boolean);
    const resultados: { persona: PersonaDirectorio; puntaje: number }[] = [];
    datos.personas.forEach((persona, i) => {
      const indice = datos.indices[i];
      const palabrasIndice = indice.split(' ');
      let puntaje = 0;
      for (const p of palabras) {
        if (palabrasIndice.includes(p)) puntaje += 3;
        else if (palabrasIndice.some((w) => w.startsWith(p))) puntaje += 2;
        else if (p.length >= 3 && indice.includes(p)) puntaje += 1;
        else return;
      }
      resultados.push({ persona, puntaje });
    });
    return resultados
      .sort((a, b) => b.puntaje - a.puntaje)
      .slice(0, Math.min(Math.max(limite, 1), 50))
      .map((r) => r.persona);
  }
}

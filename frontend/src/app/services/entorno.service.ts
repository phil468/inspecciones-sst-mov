import { Injectable } from '@angular/core';
import { environment } from '../../environments/environment';

const CLAVE = 'entorno_app';

/**
 * Entorno de la instalación: null en producción; "Pruebas" en sstpruebas.movitecnica.pe. Lo dice el
 * servidor en /api/health (clave "Entorno" de su configuración), así la misma compilación sirve en los
 * dos sitios. Se guarda para mostrar la cinta también sin conexión.
 */
@Injectable({ providedIn: 'root' })
export class EntornoService {
  nombre: string | null = localStorage.getItem(CLAVE) || (environment as { entorno?: string }).entorno || null;

  async cargar(): Promise<void> {
    this.aplicar();
    try {
      const base = environment.apiUrl.replace(/\/v1\/?$/, '');
      const respuesta = await fetch(`${base}/health`, { cache: 'no-store' });
      if (!respuesta.ok && respuesta.status !== 503) return;
      const datos = (await respuesta.json()) as { entorno?: string | null };
      this.nombre = datos.entorno || null;
      if (this.nombre) localStorage.setItem(CLAVE, this.nombre);
      else localStorage.removeItem(CLAVE);
      this.aplicar();
    } catch {
      // Sin conexión: se queda con lo último que dijo el servidor.
    }
  }

  private aplicar(): void {
    document.body.classList.toggle('con-cinta-entorno', !!this.nombre);
    const titulo = document.title.replace(/^\[[^\]]+\] /, '');
    document.title = this.nombre ? `[${this.nombre.toUpperCase()}] ${titulo}` : titulo;
  }
}

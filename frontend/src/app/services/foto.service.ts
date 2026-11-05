import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../environments/environment';

/**
 * Las fotos del servidor son privadas: una etiqueta <img> no puede enviar el
 * token, así que se descargan con autenticación y se exponen como URL local.
 */
@Injectable({ providedIn: 'root' })
export class FotoService {
  private cache = new Map<string, Promise<string>>();

  constructor(private http: HttpClient) {}

  /** Devuelve una URL lista para mostrar, o '' si la foto no está disponible. */
  async obtenerUrl(valor: string | null | undefined): Promise<string> {
    if (!valor) {
      return '';
    }

    if (valor.startsWith('data:image/') || valor.startsWith('blob:')) {
      return valor;
    }

    // Base64 sin prefijo, guardado en el dispositivo.
    if (valor.length > 1000 && !/\.(jpe?g|png|gif|webp)$/i.test(valor)) {
      return `data:image/jpeg;base64,${valor}`;
    }

    let descarga = this.cache.get(valor);
    if (!descarga) {
      descarga = this.descargar(valor);
      this.cache.set(valor, descarga);
    }

    try {
      return await descarga;
    } catch (error) {
      // Sin caché, para reintentar al recuperar la conexión.
      this.cache.delete(valor);
      console.warn('No se pudo cargar la foto:', error);
      return '';
    }
  }

  /** Libera las fotos en memoria, para que no pasen a otra sesión. */
  limpiar(): void {
    for (const descarga of this.cache.values()) {
      descarga.then((url) => URL.revokeObjectURL(url)).catch(() => {});
    }
    this.cache.clear();
  }

  private async descargar(path: string): Promise<string> {
    const blob = await firstValueFrom(
      this.http.get(`${environment.apiUrl}/fotos`, {
        params: { path },
        responseType: 'blob',
      }),
    );

    return URL.createObjectURL(blob);
  }
}

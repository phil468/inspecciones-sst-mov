import { Injectable } from '@angular/core';
import { Capacitor } from '@capacitor/core';
import { Directory, Filesystem } from '@capacitor/filesystem';
import { Share } from '@capacitor/share';
import { environment } from '../../environments/environment';

/**
 * Descarga archivos de la API (Excel, PNG) con el token de la sesión.
 * En el navegador los baja; en la app Android el WebView no descarga, así que los guarda y abre
 * «Compartir» (abrir con Excel, imprimir, enviar por WhatsApp o correo, guardar en Drive...).
 */
@Injectable({ providedIn: 'root' })
export class DescargaArchivoService {
  /** Trae el archivo como Blob. endpoint es relativo a la API: «botiquines/1/qr». */
  async obtener(endpoint: string): Promise<{ blob: Blob; nombre: string | null }> {
    const url = `${environment.apiUrl}/${endpoint.replace(/^\//, '')}`;
    const token = localStorage.getItem('auth_token');
    const r = await fetch(url, { headers: token ? { Authorization: `Bearer ${token}` } : {} });
    if (!r.ok) {
      let mensaje = `Error ${r.status}`;
      try {
        mensaje = (await r.json())?.message || mensaje;
      } catch {
        /* sin cuerpo JSON */
      }
      throw new Error(mensaje);
    }
    return { blob: await r.blob(), nombre: DescargaArchivoService.nombreDe(r.headers.get('content-disposition')) };
  }

  /** Descarga (web) o comparte (Android) el archivo. */
  async descargar(endpoint: string, nombrePorDefecto: string, tituloCompartir = 'Abrir o enviar el archivo'): Promise<void> {
    const { blob, nombre } = await this.obtener(endpoint);
    await this.guardar(blob, (nombre || nombrePorDefecto).replace(/[\\/:*?"<>|]/g, '_'), tituloCompartir);
  }

  async guardar(blob: Blob, nombre: string, tituloCompartir: string): Promise<void> {
    if (Capacitor.isNativePlatform()) {
      const base64 = await new Promise<string>((resolve, reject) => {
        const lector = new FileReader();
        lector.onload = () => resolve(String(lector.result).split(',')[1] ?? '');
        lector.onerror = () => reject(lector.error);
        lector.readAsDataURL(blob);
      });
      const archivo = await Filesystem.writeFile({ path: nombre, data: base64, directory: Directory.Cache });
      await Share.share({ title: nombre, url: archivo.uri, dialogTitle: tituloCompartir });
      return;
    }
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = nombre;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  /** Nombre del archivo de la cabecera Content-Disposition (filename* o filename). */
  static nombreDe(cabecera: string | null): string | null {
    if (!cabecera) return null;
    const utf8 = /filename\*=UTF-8''([^;]+)/i.exec(cabecera);
    if (utf8) {
      try {
        return decodeURIComponent(utf8[1].trim());
      } catch {
        /* sigue con filename */
      }
    }
    const simple = /filename="?([^";]+)"?/i.exec(cabecera);
    return simple ? simple[1].trim() : null;
  }
}

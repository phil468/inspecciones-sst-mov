import { Injectable } from '@angular/core';
import { Capacitor } from '@capacitor/core';
import { App } from '@capacitor/app';
import { AlertController } from '@ionic/angular/standalone';
import { ApiService } from './api.service';
import { environment } from '../../environments/environment';

export interface VersionAndroid {
  version?: string;
  /** versionCode del APK: sube con cada versión. */
  codigo?: number;
  /** Ruta del APK en el servidor (/descargas/inspecciones-sst.apk). */
  url: string;
  notas?: string;
  fecha?: string;
  tamano_mb?: number;
}

const CLAVE_POSPUESTA = 'actualizacion_pospuesta';

/**
 * Avisa en la app Android cuando hay un APK más nuevo publicado en el servidor y lo descarga con
 * el navegador del teléfono (Android pide confirmar la instalación). En la web no hace nada: la
 * web siempre carga la última versión.
 */
@Injectable({ providedIn: 'root' })
export class ActualizacionAppService {
  private revisada = false;

  constructor(private api: ApiService, private alert: AlertController) {}

  /** Versión publicada (o null si no hay APK en el servidor). */
  async publicada(): Promise<VersionAndroid | null> {
    try {
      const r: any = await this.api.get('/app/android');
      return r?.data?.url ? (r.data as VersionAndroid) : null;
    } catch {
      return null;
    }
  }

  /** Dirección completa del APK (en la app, la API está en otro origen). */
  urlCompleta(v: VersionAndroid): string {
    const base = environment.apiUrl.replace(/\/api\/v1\/?$/, '');
    return /^https?:/i.test(v.url) ? v.url : `${base}${v.url}`;
  }

  /**
   * En el APK: la versión publicada si es más nueva que la instalada (o null). Sirve para la tarjeta
   * de Inicio, que se ve aunque el aviso se haya pospuesto con «Más tarde».
   */
  async nuevaDisponible(): Promise<VersionAndroid | null> {
    if (!Capacitor.isNativePlatform()) return null;
    const [info, publicada] = await Promise.all([App.getInfo().catch(() => null), this.publicada()]);
    const instalada = Number(info?.build ?? 0);
    return publicada?.codigo && instalada && publicada.codigo > instalada ? publicada : null;
  }

  /** Descarga el APK con el navegador del teléfono (Android pide confirmar la instalación). */
  descargar(v: VersionAndroid): void {
    window.open(this.urlCompleta(v), '_system');
  }

  /** Una vez por sesión, al abrir la app Android. */
  async revisar(): Promise<void> {
    if (this.revisada || !Capacitor.isNativePlatform()) return;
    this.revisada = true;
    const [info, publicada] = await Promise.all([App.getInfo().catch(() => null), this.publicada()]);
    const instalada = Number(info?.build ?? 0);
    if (!publicada?.codigo || !instalada || publicada.codigo <= instalada) return;

    // «Más tarde» la pospone un día (salvo que salga otra versión).
    try {
      const pospuesta = JSON.parse(localStorage.getItem(CLAVE_POSPUESTA) ?? 'null');
      if (pospuesta?.codigo === publicada.codigo && Date.now() - pospuesta.cuando < 24 * 3600 * 1000) return;
    } catch {
      /* sin dato */
    }

    const a = await this.alert.create({
      header: 'Nueva versión disponible',
      subHeader: `Versión ${publicada.version ?? publicada.codigo}` + (info?.version ? ` (tienes la ${info.version})` : ''),
      message: (publicada.notas ? publicada.notas + ' ' : '') +
        'Sincroniza antes de actualizar. Al descargarla, abre el archivo y confirma la instalación.',
      buttons: [
        { text: 'Más tarde', role: 'cancel' },
        { text: 'Descargar', role: 'confirm' },
      ],
    });
    await a.present();
    const { role } = await a.onDidDismiss();
    if (role === 'confirm') {
      // Una dirección externa la abre el navegador del teléfono, que descarga el APK.
      this.descargar(publicada);
    } else {
      try {
        localStorage.setItem(CLAVE_POSPUESTA, JSON.stringify({ codigo: publicada.codigo, cuando: Date.now() }));
      } catch {
        /* sin almacenamiento */
      }
    }
  }
}

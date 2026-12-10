import { Component, ElementRef, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { AlertController, LoadingController, ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Camera, CameraResultType, CameraSource } from '@capacitor/camera';
import { v4 as uuidv4 } from 'uuid';
import { addIcons } from 'ionicons';
import {
  addOutline, arrowBackOutline, cameraOutline, checkmarkDoneOutline, helpCircleOutline, imagesOutline,
  removeOutline, saveOutline,
} from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { ImageService } from '../../services/image.service';
import { NetworkService } from '../../services/network.service';
import { RecorridoService } from '../../services/recorrido.service';
import { SignaturePadComponent } from '../../components/signature-pad/signature-pad.component';
import { FirmaGuardadaComponent } from '../../components/firma-guardada/firma-guardada.component';
import {
  Botiquin, BotiquinInsumo, estadoInsumo, EstadoInsumo, hoyLima, mensajeDeError, MESES, mesActualLima,
  TEXTO_ESTADO, textoMinimo, TIPOS_BOTIQUIN,
} from './botiquin.model';
import { RECORRIDO_INSPECCION } from './recorridos';

interface Conteo {
  insumo: BotiquinInsumo;
  cantidad: number | null;
  vence: string | null;
}

/**
 * Inspección mensual de un botiquín. Por cada insumo se anota cantidad y vencimiento (el más
 * próximo); la conformidad se calcula sola: un insumo bajo el mínimo o vencido la hace no conforme.
 * La foto es obligatoria; la ubicación se toma si el teléfono la da. Necesita conexión.
 */
@Component({
  selector: 'app-inspeccion-botiquin-form',
  templateUrl: './inspeccion-botiquin-form.page.html',
  styleUrls: ['./inspeccion-botiquin-form.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, RouterLink, SignaturePadComponent, FirmaGuardadaComponent],
})
export class InspeccionBotiquinFormPage implements OnInit {
  botiquin?: Botiquin;
  conteos: Conteo[] = [];
  observaciones = '';
  foto: string | null = null;
  ubicacion: { latitud: number; longitud: number } | null = null;
  firma: string | null = null;
  cargando = true;
  guardando = false;
  yaInspeccionado = false;
  private readonly localId = uuidv4();
  readonly hoy = hoyLima();
  readonly mes = MESES[mesActualLima().mes - 1];
  readonly tipos = TIPOS_BOTIQUIN;
  readonly textoMinimo = textoMinimo;
  readonly textoEstado = TEXTO_ESTADO;

  constructor(
    private route: ActivatedRoute,
    private router: Router,
    private api: ApiService,
    private auth: AuthService,
    private images: ImageService,
    private network: NetworkService,
    private toastCtrl: ToastController,
    private alertCtrl: AlertController,
    private loadingCtrl: LoadingController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({
      addOutline, arrowBackOutline, cameraOutline, checkmarkDoneOutline, helpCircleOutline, imagesOutline,
      removeOutline, saveOutline,
    });
  }

  get miPersonalId(): number | null {
    return this.auth.currentUserValue?.personal_id ?? null;
  }

  get miNombre(): string {
    return this.auth.currentUserValue?.name ?? '';
  }

  async ngOnInit() {
    const id = Number(this.route.snapshot.paramMap.get('id'));
    try {
      const r = await this.api.get<any>(`botiquines/${id}`);
      this.botiquin = r.data as Botiquin;
      const actual = mesActualLima();
      const u = this.botiquin.ultima_inspeccion;
      this.yaInspeccionado = !!u && u.anio === actual.anio && u.mes === actual.mes;
      const ins = await this.api.get<any>(`botiquin-insumos?tipo=${this.botiquin.tipo}&solo_activos=1`);
      this.conteos = (ins?.data ?? []).map((insumo: BotiquinInsumo) => ({ insumo, cantidad: null, vence: null }));
      if (!this.yaInspeccionado) this.recorrido.ofrecer('botiquines-inspeccion', this.host.nativeElement, RECORRIDO_INSPECCION);
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo cargar el botiquín', 'danger');
      this.volver();
    } finally {
      this.cargando = false;
    }
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-inspeccion', this.host.nativeElement, RECORRIDO_INSPECCION);
  }

  estado(c: Conteo): EstadoInsumo {
    return estadoInsumo(c.insumo, c.cantidad === null ? null : Number(c.cantidad), c.vence, this.hoy);
  }

  cambiar(c: Conteo, delta: number) {
    const actual = c.cantidad === null || (c.cantidad as any) === '' ? (delta > 0 ? 0 : 0) : Number(c.cantidad);
    c.cantidad = Math.max(0, actual + delta);
  }

  /** Pone el mínimo en los insumos que aún no se contaron (atajo cuando el botiquín está completo). */
  completarMinimos() {
    for (const c of this.conteos) if (c.cantidad === null || (c.cantidad as any) === '') c.cantidad = c.insumo.minimo;
  }

  get contados(): number {
    return this.conteos.filter((c) => this.estado(c) !== 'pendiente').length;
  }

  get problemas(): { faltan: Conteo[]; vencidos: Conteo[]; sinFecha: Conteo[]; porVencer: Conteo[] } {
    const por = (e: EstadoInsumo) => this.conteos.filter((c) => this.estado(c) === e);
    return { faltan: por('falta'), vencidos: por('vencido'), sinFecha: por('sin-fecha'), porVencer: por('por-vencer') };
  }

  get completo(): boolean {
    return this.conteos.length > 0 && this.conteos.every((c) => !['pendiente', 'sin-fecha'].includes(this.estado(c)));
  }

  get conforme(): boolean {
    const p = this.problemas;
    return this.completo && p.faltan.length === 0 && p.vencidos.length === 0;
  }

  nombres(lista: Conteo[]): string {
    return lista.map((c) => c.insumo.nombre).join(', ');
  }

  async tomarFoto(origen: 'camara' | 'galeria' = 'camara') {
    try {
      const imagen = await Camera.getPhoto({
        quality: 80,
        allowEditing: false,
        resultType: CameraResultType.DataUrl,
        source: origen === 'galeria' ? CameraSource.Photos : CameraSource.Camera,
        saveToGallery: false,
      });
      this.foto = imagen.dataUrl ? await this.images.optimizeDataUrl(imagen.dataUrl) : null;
      if (!this.foto) this.toast('No se pudo capturar la foto', 'danger');
      else this.tomarUbicacion();
    } catch (e: any) {
      if (!String(e?.message ?? '').toLowerCase().includes('cancel')) this.toast('No se pudo abrir la cámara', 'danger');
    }
  }

  /** Ubicación de referencia; si el teléfono no la da, la inspección se registra igual. */
  private tomarUbicacion() {
    if (!('geolocation' in navigator)) return;
    navigator.geolocation.getCurrentPosition(
      (p) => (this.ubicacion = {
        latitud: Math.round(p.coords.latitude * 1e6) / 1e6,
        longitud: Math.round(p.coords.longitude * 1e6) / 1e6,
      }),
      () => (this.ubicacion = null),
      { enableHighAccuracy: true, timeout: 10000, maximumAge: 60000 },
    );
  }

  async guardar() {
    if (!this.completo) {
      this.toast('Anota la cantidad de todos los insumos y el vencimiento de los que vencen', 'warning');
      return;
    }
    if (!this.foto) {
      this.toast('Toma la foto del botiquín', 'warning');
      return;
    }
    if (!(await this.network.getCurrentStatus())) {
      this.toast('Sin conexión: conéctate para registrar la inspección', 'warning');
      return;
    }
    const resumen = this.conforme
      ? 'El botiquín queda conforme.'
      : 'El botiquín queda no conforme.' +
        (this.problemas.vencidos.length ? `\nVencidos: ${this.nombres(this.problemas.vencidos)}` : '') +
        (this.problemas.faltan.length ? `\nBajo el mínimo: ${this.nombres(this.problemas.faltan)}` : '');
    const alerta = await this.alertCtrl.create({
      header: `Registrar inspección de ${this.mes.toLowerCase()}`,
      cssClass: 'alerta-detalle',
      message: `${resumen}\n\nUna vez registrada no se puede editar.`,
      buttons: [
        { text: 'Revisar', role: 'cancel' },
        { text: 'Registrar', role: 'confirm' },
      ],
    });
    await alerta.present();
    if ((await alerta.onDidDismiss()).role !== 'confirm') return;

    this.guardando = true;
    const cargando = await this.loadingCtrl.create({ message: 'Registrando inspección...' });
    await cargando.present();
    try {
      const r: any = await this.api.post('botiquin-inspecciones', {
        local_id: this.localId,
        botiquin_id: this.botiquin!.id,
        items: this.conteos.map((c) => ({
          insumo_id: c.insumo.id,
          cantidad: Math.trunc(Number(c.cantidad)),
          fecha_vencimiento: c.insumo.controla_vencimiento && Number(c.cantidad) > 0 ? c.vence : null,
        })),
        foto: this.foto,
        observaciones: this.observaciones.trim() || null,
        latitud: this.ubicacion?.latitud ?? null,
        longitud: this.ubicacion?.longitud ?? null,
        firma: this.firma,
      });
      const id = r?.data?.id ?? r?.data?.resumen?.id;
      this.toast(r?.message || 'Inspección registrada', this.conforme ? 'success' : 'warning');
      this.router.navigate(['/inspeccion-botiquines', id], { replaceUrl: true });
    } catch (e: any) {
      if (e?.status === 409 && e?.error?.data?.id) {
        this.toast(e.message, 'warning');
        this.router.navigate(['/inspeccion-botiquines', e.error.data.id], { replaceUrl: true });
        return;
      }
      this.toast(mensajeDeError(e, 'No se pudo registrar la inspección'), 'danger');
    } finally {
      this.guardando = false;
      await cargando.dismiss();
    }
  }

  volver() {
    this.router.navigate(['/inspeccion-botiquines']);
  }

  private async toast(message: string, color: string) {
    const t = await this.toastCtrl.create({ message, duration: 3500, position: 'bottom', color });
    await t.present();
  }
}

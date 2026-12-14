import { Component, ElementRef, OnDestroy, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { addIcons } from 'ionicons';
import { arrowBackOutline, downloadOutline, locationOutline, helpCircleOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { DescargaArchivoService } from '../../services/descarga-archivo.service';
import { fechaHoraLima, MESES, ResumenInspeccionBotiquin, TIPOS_BOTIQUIN } from './botiquin.model';
import { RecorridoService } from '../../services/recorrido.service';
import { RECORRIDO_INSPECCION_DETALLE } from './recorridos';

interface ItemInspeccion {
  id: number;
  nombre_insumo: string;
  presentacion: string | null;
  unidad: string;
  minimo: number;
  cantidad: number;
  fecha_vencimiento: string | null;
  cumple: boolean;
  vencido: boolean;
}

/** Detalle de una inspección de botiquín ya registrada (queda cerrada: solo lectura). */
@Component({
  selector: 'app-inspeccion-botiquin-detalle',
  templateUrl: './inspeccion-botiquin-detalle.page.html',
  styleUrls: ['./inspeccion-botiquin-form.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule],
})
export class InspeccionBotiquinDetallePage implements OnInit, OnDestroy {
  resumen?: ResumenInspeccionBotiquin;
  items: ItemInspeccion[] = [];
  observaciones: string | null = null;
  firma: string | null = null;
  latitud: number | null = null;
  longitud: number | null = null;
  fotoUrl: string | null = null;
  cargando = true;
  descargando = false;
  readonly meses = MESES;
  readonly tipos = TIPOS_BOTIQUIN;
  readonly fechaHora = fechaHoraLima;

  constructor(
    private route: ActivatedRoute,
    private router: Router,
    private api: ApiService,
    private auth: AuthService,
    private descargas: DescargaArchivoService,
    private toastCtrl: ToastController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ helpCircleOutline, arrowBackOutline, downloadOutline, locationOutline });
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-inspeccion-detalle', this.host.nativeElement, RECORRIDO_INSPECCION_DETALLE);
  }

  async ngOnInit() {
    const id = Number(this.route.snapshot.paramMap.get('id'));
    try {
      const r = await this.api.get<any>(`botiquin-inspecciones/${id}`);
      const d = r.data;
      this.resumen = d.resumen;
      this.items = d.items ?? [];
      this.observaciones = d.observaciones;
      this.firma = d.firma;
      this.latitud = d.latitud;
      this.longitud = d.longitud;
      this.descargas.obtener(`botiquin-inspecciones/${id}/foto`)
        .then(({ blob }) => (this.fotoUrl = URL.createObjectURL(blob)))
        .catch(() => (this.fotoUrl = null));
    } catch (e: any) {
      const t = await this.toastCtrl.create({ message: e?.message || 'No se pudo cargar la inspección', duration: 3000, color: 'danger' });
      await t.present();
      this.volver();
    } finally {
      this.cargando = false;
    }
  }

  get puedeDescargar(): boolean {
    return ['botiquines.view', 'botiquines.inspeccionar', 'botiquines.validar'].some((p) => this.auth.hasPermission(p));
  }

  /** Formato SIG-FR-055 del botiquín, con todo el año. */
  async excel() {
    const r = this.resumen;
    if (!r || this.descargando) return;
    this.descargando = true;
    try {
      await this.descargas.descargar(`botiquin-inspecciones/excel?botiquinId=${r.botiquin_id}&anio=${r.anio}`, `SIG-FR-055_${r.codigo}.xlsx`);
    } catch (e: any) {
      const t = await this.toastCtrl.create({ message: e?.message || 'No se pudo generar el Excel', duration: 3000, color: 'danger' });
      await t.present();
    } finally {
      this.descargando = false;
    }
  }

  ngOnDestroy() {
    if (this.fotoUrl) URL.revokeObjectURL(this.fotoUrl);
  }

  /** Fecha AAAA-MM-DD como DD/MM/AAAA. */
  fecha(f: string | null): string {
    if (!f) return '—';
    const [a, m, d] = f.split('-');
    return `${d}/${m}/${a}`;
  }

  get mapa(): string | null {
    return this.latitud != null && this.longitud != null
      ? `https://www.google.com/maps?q=${this.latitud},${this.longitud}`
      : null;
  }

  volver() {
    this.router.navigate(['/inspeccion-botiquines']);
  }
}

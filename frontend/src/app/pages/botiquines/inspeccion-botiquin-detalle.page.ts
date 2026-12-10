import { Component, OnDestroy, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { addIcons } from 'ionicons';
import { arrowBackOutline, locationOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { DescargaArchivoService } from '../../services/descarga-archivo.service';
import { fechaHoraLima, MESES, ResumenInspeccionBotiquin, TIPOS_BOTIQUIN } from './botiquin.model';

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
  readonly meses = MESES;
  readonly tipos = TIPOS_BOTIQUIN;
  readonly fechaHora = fechaHoraLima;

  constructor(
    private route: ActivatedRoute,
    private router: Router,
    private api: ApiService,
    private descargas: DescargaArchivoService,
    private toastCtrl: ToastController,
  ) {
    addIcons({ arrowBackOutline, locationOutline });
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

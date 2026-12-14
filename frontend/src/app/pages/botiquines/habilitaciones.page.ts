import { Component, ElementRef, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { AlertController, ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { addIcons } from 'ionicons';
import { add, closeCircleOutline, peopleOutline, helpCircleOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { NetworkService } from '../../services/network.service';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../components/lista-catalogo/aviso-sin-conexion.component';
import { fechaCorta } from './botiquin.model';
import { RecorridoService } from '../../services/recorrido.service';
import { RECORRIDO_HABILITACIONES } from './recorridos';

interface Habilitacion {
  id: number;
  persona: string;
  codigo: string | null;
  hasta: string;
  habilitado_por: string | null;
  tiene_usuario: boolean;
}

/** Personas habilitadas temporalmente para inspeccionar botiquines; tocar una permite quitarla. */
@Component({
  selector: 'app-habilitaciones-botiquin',
  templateUrl: './habilitaciones.page.html',
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class HabilitacionesPage {
  lista: Habilitacion[] = [];
  cargando = false;
  readonly fecha = fechaCorta;

  constructor(
    private router: Router,
    private api: ApiService,
    private network: NetworkService,
    private alertCtrl: AlertController,
    private toastCtrl: ToastController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ helpCircleOutline, add, closeCircleOutline, peopleOutline });
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-habilitaciones', this.host.nativeElement, RECORRIDO_HABILITACIONES);
  }

  async ionViewWillEnter() {
    await this.cargar();
  }

  async recargar(ev: any) {
    await this.cargar();
    ev?.target?.complete();
  }

  async cargar() {
    if (!(await this.network.getCurrentStatus())) return;
    this.cargando = true;
    try {
      const r = await this.api.get<any>('botiquin-habilitaciones');
      this.lista = r?.data ?? [];
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo cargar la lista', 'danger');
    } finally {
      this.cargando = false;
    }
  }

  nueva() {
    this.router.navigate(['/inspeccion-botiquines/habilitaciones/nueva']);
  }

  async quitar(h: Habilitacion) {
    const que = h.codigo ? `el botiquín ${h.codigo}` : 'los botiquines';
    const a = await this.alertCtrl.create({
      header: 'Quitar habilitación',
      message: `${h.persona} ya no podrá inspeccionar ${que}. Las inspecciones que registró se conservan.`,
      buttons: [{ text: 'Cancelar', role: 'cancel' }, { text: 'Quitar', role: 'destructive' }],
    });
    await a.present();
    if ((await a.onDidDismiss()).role !== 'destructive') return;
    try {
      await this.api.delete(`botiquin-habilitaciones/${h.id}`);
      this.toast('Habilitación quitada', 'success');
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo quitar', 'danger');
    }
    await this.cargar();
  }

  private async toast(message: string, color: string) {
    const t = await this.toastCtrl.create({ message, duration: 3000, position: 'bottom', color });
    await t.present();
  }
}

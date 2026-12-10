import { Component, ElementRef, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { addIcons } from 'ionicons';
import { add, helpCircleOutline, medkitOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { RecorridoService } from '../../services/recorrido.service';
import { NetworkService } from '../../services/network.service';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../components/lista-catalogo/aviso-sin-conexion.component';
import { filtrarCatalogo, FiltroEstado } from '../../components/lista-catalogo/filtro-catalogo';
import { BotiquinInsumo, textoMinimo, TipoBotiquin } from './botiquin.model';
import { RECORRIDO_INSUMOS } from './recorridos';

/** Insumos y mínimos de cada tipo de botiquín, en el orden de las columnas del formato SIG-FR-055. */
@Component({
  selector: 'app-insumos-lista',
  templateUrl: './insumos-lista.page.html',
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class InsumosListaPage {
  insumos: BotiquinInsumo[] = [];
  filtrados: BotiquinInsumo[] = [];
  tipo: TipoBotiquin = 'fijo';
  estado: FiltroEstado = 'activo';
  busqueda = '';
  cargando = false;
  readonly textoMinimo = textoMinimo;

  constructor(
    private router: Router,
    private api: ApiService,
    private auth: AuthService,
    private network: NetworkService,
    private toastCtrl: ToastController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ add, helpCircleOutline, medkitOutline });
  }

  async ionViewWillEnter() {
    const t = sessionStorage.getItem('insumos_tipo');
    if (t === 'fijo' || t === 'portatil') this.tipo = t;
    await this.cargar();
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-insumos', this.host.nativeElement, RECORRIDO_INSUMOS);
  }

  async recargar(ev: any) {
    await this.cargar();
    ev?.target?.complete();
  }

  async cargar() {
    if (!(await this.network.getCurrentStatus())) return;
    this.cargando = true;
    try {
      const r = await this.api.get<any>('botiquin-insumos');
      this.insumos = r?.data ?? [];
      this.filtrar();
    } catch (e: any) {
      this.toast(e?.message || 'No se pudieron cargar los insumos', 'danger');
    } finally {
      this.cargando = false;
    }
  }

  filtrar() {
    sessionStorage.setItem('insumos_tipo', this.tipo);
    this.filtrados = filtrarCatalogo(
      this.insumos.filter((i) => i.tipo === this.tipo),
      this.busqueda,
      (i) => [i.nombre, i.presentacion],
      this.estado,
      (i) => i.activo,
    );
  }

  get totalTipo(): number {
    return this.insumos.filter((i) => i.tipo === this.tipo).length;
  }

  nuevo() {
    this.router.navigate(['/botiquines/insumos/nuevo'], { queryParams: { tipo: this.tipo } });
  }

  abrir(i: BotiquinInsumo) {
    this.router.navigate(['/botiquines/insumos/editar', i.id]);
  }

  puede(permiso: string): boolean {
    return this.auth.hasPermission(permiso);
  }

  private async toast(message: string, color: string) {
    const t = await this.toastCtrl.create({ message, duration: 3000, position: 'bottom', color });
    await t.present();
  }
}

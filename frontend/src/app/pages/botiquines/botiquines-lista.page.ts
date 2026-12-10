import { Component, ElementRef, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { LoadingController, ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { addIcons } from 'ionicons';
import { add, listOutline, helpCircleOutline, medkitOutline, qrCodeOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { RecorridoService } from '../../services/recorrido.service';
import { NetworkService } from '../../services/network.service';
import { DescargaArchivoService } from '../../services/descarga-archivo.service';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../components/lista-catalogo/aviso-sin-conexion.component';
import { filtrarCatalogo, FiltroEstado } from '../../components/lista-catalogo/filtro-catalogo';
import { Botiquin, MESES, mesActualLima, TIPOS_BOTIQUIN } from './botiquin.model';
import { RECORRIDO_CATALOGO } from './recorridos';

/**
 * Lista de botiquines (estándar de catálogos: la fila abre la ficha; eliminar está en la ficha).
 * Marca solo lo que requiere atención: inactivo, no conforme o sin inspección este mes.
 * «Imprimir QR» descarga la hoja A4 con las etiquetas de los botiquines que se ven en la lista.
 */
@Component({
  selector: 'app-botiquines-lista',
  templateUrl: './botiquines-lista.page.html',
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class BotiquinesListaPage {
  botiquines: Botiquin[] = [];
  filtrados: Botiquin[] = [];
  busqueda = '';
  estado: FiltroEstado = 'activo';
  tipo: 'todos' | 'fijo' | 'portatil' = 'todos';
  cargando = false;
  readonly tipos = TIPOS_BOTIQUIN;
  readonly mesActual = mesActualLima();
  readonly nombreMesActual = MESES[this.mesActual.mes - 1];

  constructor(
    private router: Router,
    private api: ApiService,
    private auth: AuthService,
    private network: NetworkService,
    private descargas: DescargaArchivoService,
    private toastCtrl: ToastController,
    private loadingCtrl: LoadingController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ add, listOutline, helpCircleOutline, medkitOutline, qrCodeOutline });
  }

  async ionViewWillEnter() {
    await this.cargar();
    this.recorrido.ofrecer('botiquines-catalogo', this.host.nativeElement, RECORRIDO_CATALOGO);
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-catalogo', this.host.nativeElement, RECORRIDO_CATALOGO);
  }

  async recargar(ev: any) {
    await this.cargar();
    ev?.target?.complete();
  }

  async cargar() {
    if (!(await this.network.getCurrentStatus())) return;
    this.cargando = true;
    try {
      const r = await this.api.get<any>('botiquines');
      this.botiquines = r?.data ?? [];
      this.filtrar();
    } catch (e: any) {
      this.toast(e?.message || 'No se pudieron cargar los botiquines', 'danger');
    } finally {
      this.cargando = false;
    }
  }

  filtrar() {
    const porTipo = this.tipo === 'todos' ? this.botiquines : this.botiquines.filter((b) => b.tipo === this.tipo);
    this.filtrados = filtrarCatalogo(
      porTipo,
      this.busqueda,
      (b) => [b.codigo, b.descripcion, b.sede, b.ubicacion, b.placa, b.marca, b.tipo_vehiculo],
      this.estado,
      (b) => b.activo,
    );
  }

  get hayFiltros(): boolean {
    return this.tipo !== 'todos' || this.estado !== 'activo';
  }

  inspeccionadoEsteMes(b: Botiquin): boolean {
    const u = b.ultima_inspeccion;
    return !!u && u.anio === this.mesActual.anio && u.mes === this.mesActual.mes;
  }

  noConforme(b: Botiquin): boolean {
    return this.inspeccionadoEsteMes(b) && b.ultima_inspeccion?.conforme === false;
  }

  async imprimirQr() {
    if (!this.filtrados.length) {
      this.toast('No hay botiquines en la lista para imprimir', 'warning');
      return;
    }
    const cargando = await this.loadingCtrl.create({ message: 'Preparando etiquetas QR...' });
    await cargando.present();
    try {
      const ids = this.filtrados.map((b) => b.id).join(',');
      await this.descargas.descargar(`botiquines/qr-imprimible?ids=${ids}`, 'QR-botiquines.xlsx', 'Imprimir o enviar los QR');
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo generar la hoja de QR', 'danger');
    } finally {
      await cargando.dismiss();
    }
  }

  nuevo() {
    this.router.navigate(['/botiquines/nuevo']);
  }

  abrir(b: Botiquin) {
    this.router.navigate(['/botiquines/editar', b.id]);
  }

  insumos() {
    this.router.navigate(['/botiquines/insumos']);
  }

  puede(permiso: string): boolean {
    return this.auth.hasPermission(permiso);
  }

  private async toast(message: string, color: string) {
    const t = await this.toastCtrl.create({ message, duration: 3000, position: 'bottom', color });
    await t.present();
  }
}

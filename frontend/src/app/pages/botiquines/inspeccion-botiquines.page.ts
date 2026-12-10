import { Component, CUSTOM_ELEMENTS_SCHEMA, ElementRef } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ActionSheetController, LoadingController, ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { addIcons } from 'ionicons';
import { checkmarkCircleOutline, downloadOutline, helpCircleOutline, medkitOutline, personAddOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { BotiquinAccesoService } from '../../services/botiquin-acceso.service';
import { DescargaArchivoService } from '../../services/descarga-archivo.service';
import { NetworkService } from '../../services/network.service';
import { RecorridoService } from '../../services/recorrido.service';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../components/lista-catalogo/aviso-sin-conexion.component';
import { normalizar } from '../../components/lista-catalogo/filtro-catalogo';
import {
  Botiquin, ESTADOS_USO, EstadoUso, fechaCorta, fechaHoraLima, MESES, mesActualLima, ResumenInspeccionBotiquin,
  TIPOS_BOTIQUIN, UsoBotiquin,
} from './botiquin.model';
import { RECORRIDO_LISTA } from './recorridos';

/**
 * Inspección mensual de botiquines: los pendientes del mes (la fila abre la inspección) y las
 * inspecciones ya registradas de cualquier mes (la fila abre el detalle).
 */
@Component({
  selector: 'app-inspeccion-botiquines',
  templateUrl: './inspeccion-botiquines.page.html',
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class InspeccionBotiquinesPage {
  vista: 'pendientes' | 'inspeccionados' | 'usos' = 'pendientes';
  busqueda = '';
  cargando = false;
  botiquines: Botiquin[] = [];
  inspecciones: ResumenInspeccionBotiquin[] = [];
  /** Usos registrados desde el QR. */
  usos: UsoBotiquin[] = [];
  usosPendientes = 0;
  estadoUso: EstadoUso | 'todos' = 'pendiente';
  readonly estadosUso = ESTADOS_USO;
  readonly actual = mesActualLima();
  /** Mes elegido para «Inspeccionados», como «2026-12». */
  periodo = `${this.actual.anio}-${this.actual.mes}`;
  readonly periodos: { valor: string; texto: string }[] = [];
  readonly tipos = TIPOS_BOTIQUIN;
  readonly meses = MESES;
  readonly fechaHora = fechaHoraLima;

  constructor(
    private router: Router,
    private api: ApiService,
    private auth: AuthService,
    readonly acceso: BotiquinAccesoService,
    private network: NetworkService,
    private toastCtrl: ToastController,
    private hojas: ActionSheetController,
    private loadingCtrl: LoadingController,
    private descargas: DescargaArchivoService,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ checkmarkCircleOutline, downloadOutline, helpCircleOutline, medkitOutline, personAddOutline });
    for (let i = 0; i < 12; i++) {
      const f = new Date(Date.UTC(this.actual.anio, this.actual.mes - 1 - i, 1));
      const anio = f.getUTCFullYear();
      const mes = f.getUTCMonth() + 1;
      this.periodos.push({ valor: `${anio}-${mes}`, texto: `${MESES[mes - 1]} ${anio}` });
    }
  }

  get nombreMes(): string {
    return MESES[this.actual.mes - 1];
  }

  get puedeInspeccionar(): boolean {
    return this.auth.hasPermission('botiquines.inspeccionar') || this.acceso.habilitado;
  }

  /** Fecha hasta la que está habilitado quien no tiene el permiso en su rol. */
  get habilitadoHasta(): string {
    return this.acceso.habilitado && !this.auth.hasPermission('botiquines.inspeccionar')
      ? fechaCorta(this.acceso.acceso?.hasta) : '';
  }

  get puedeVerUsos(): boolean {
    return this.auth.hasPermission('botiquines.validar') || this.auth.hasPermission('botiquines.view');
  }

  get puedeDescargar(): boolean {
    return ['botiquines.view', 'botiquines.inspeccionar', 'botiquines.validar'].some((p) => this.auth.hasPermission(p));
  }

  /** Excel SIG-FR-055 del semestre actual o del anterior. */
  async elegirExcel() {
    const semestre = this.actual.mes <= 6 ? 1 : 2;
    const anterior = semestre === 2 ? { anio: this.actual.anio, semestre: 1 } : { anio: this.actual.anio - 1, semestre: 2 };
    const opcion = (tipo: 'fijo' | 'portatil', p: { anio: number; semestre: number }) => ({
      text: `${tipo === 'fijo' ? 'Fijos' : 'Movilidades'} · ${p.semestre === 1 ? 'enero–junio' : 'julio–diciembre'} ${p.anio}`,
      handler: () => void this.bajarExcel(`tipo=${tipo}&anio=${p.anio}&semestre=${p.semestre}`),
    });
    const actual = { anio: this.actual.anio, semestre };
    const buttons = [opcion('fijo', actual), opcion('portatil', actual), opcion('fijo', anterior), opcion('portatil', anterior)];
    const hoja = await this.hojas.create({
      header: 'Descargar Excel SIG-FR-055',
      cssClass: 'hoja-acciones',
      buttons: [...buttons, { text: 'Cancelar', role: 'cancel' }],
    });
    await hoja.present();
  }

  private async bajarExcel(consulta: string) {
    const cargando = await this.loadingCtrl.create({ message: 'Generando el Excel...' });
    await cargando.present();
    try {
      await this.descargas.descargar(`botiquin-inspecciones/excel?${consulta}`, 'SIG-FR-055.xlsx');
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo generar el Excel', 'danger');
    } finally {
      await cargando.dismiss();
    }
  }

  async cargarUsos() {
    if (!this.puedeVerUsos) return;
    try {
      const r = await this.api.get<any>(`botiquin-usos?estado=${this.estadoUso === 'todos' ? '' : this.estadoUso}`);
      this.usos = r?.data ?? [];
      this.usosPendientes = r?.pendientes ?? 0;
    } catch (e: any) {
      this.toast(e?.message || 'No se pudieron cargar los usos', 'danger');
    }
  }

  get usosFiltrados(): UsoBotiquin[] {
    return this.usos.filter((u) => this.coincide([u.codigo, u.botiquin_descripcion, u.persona]));
  }

  textoItems(u: UsoBotiquin): string {
    return u.items.map((i) => `${i.cantidad} ${i.nombre_insumo}`).join(', ');
  }

  abrirUso(u: UsoBotiquin) {
    this.router.navigate(['/inspeccion-botiquines/usos', u.id]);
  }

  habilitaciones() {
    this.router.navigate(['/inspeccion-botiquines/habilitaciones']);
  }

  async ionViewWillEnter() {
    const acceso = this.acceso.refrescar();
    await this.cargar();
    await acceso;
    this.recorrido.ofrecer('botiquines-lista', this.host.nativeElement, RECORRIDO_LISTA);
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-lista', this.host.nativeElement, RECORRIDO_LISTA);
  }

  async recargar(ev: any) {
    await this.cargar();
    ev?.target?.complete();
  }

  async cargar() {
    if (!(await this.network.getCurrentStatus())) return;
    this.cargando = true;
    try {
      const [anio, mes] = this.periodo.split('-');
      const [b, i] = await Promise.all([
        this.api.get<any>('botiquines?solo_activos=1'),
        this.api.get<any>(`botiquin-inspecciones?anio=${anio}&mes=${mes}`),
        this.cargarUsos(),
      ]);
      this.botiquines = b?.data ?? [];
      this.inspecciones = i?.data ?? [];
    } catch (e: any) {
      this.toast(e?.message || 'No se pudieron cargar los botiquines', 'danger');
    } finally {
      this.cargando = false;
    }
  }

  private coincide(campos: unknown[]): boolean {
    const q = normalizar(this.busqueda);
    return !q || campos.some((c) => normalizar(c).includes(q));
  }

  /** Activos sin inspección en el mes actual. */
  get pendientes(): Botiquin[] {
    return this.botiquines.filter((b) => {
      const u = b.ultima_inspeccion;
      const hecha = !!u && u.anio === this.actual.anio && u.mes === this.actual.mes;
      return !hecha && this.coincide([b.codigo, b.descripcion, b.placa, b.sede]);
    });
  }

  get inspeccionados(): ResumenInspeccionBotiquin[] {
    return this.inspecciones.filter((i) => this.coincide([i.codigo, i.descripcion, i.inspeccionado_por]));
  }

  get totalPendientes(): number {
    return this.botiquines.filter((b) => {
      const u = b.ultima_inspeccion;
      return !(u && u.anio === this.actual.anio && u.mes === this.actual.mes);
    }).length;
  }

  inspeccionar(b: Botiquin) {
    if (!this.puedeInspeccionar) {
      this.toast('No tienes permiso para registrar inspecciones de botiquín', 'warning');
      return;
    }
    this.router.navigate(['/inspeccion-botiquines/nueva', b.id]);
  }

  abrir(i: ResumenInspeccionBotiquin) {
    this.router.navigate(['/inspeccion-botiquines', i.id]);
  }

  private async toast(message: string, color: string) {
    const t = await this.toastCtrl.create({ message, duration: 3000, position: 'bottom', color });
    await t.present();
  }
}

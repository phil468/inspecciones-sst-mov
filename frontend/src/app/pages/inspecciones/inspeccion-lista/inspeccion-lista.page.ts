import { Capacitor } from '@capacitor/core';
import { estadoVisible } from '../../../models/estados-hallazgo';
import { formatoFecha, formatoFechaHora } from '../../../models/zona-horaria';
import { AvisosInspeccionComponent } from '../../../components/avisos-inspeccion/avisos-inspeccion.component';
import { CampoBuscableComponent, OpcionBuscable } from '../../../components/campo-buscable/campo-buscable.component';
import { Directory, Filesystem } from '@capacitor/filesystem';
import { Share } from '@capacitor/share';
import { Component, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { AuthService } from '../../../services/auth.service';
import {
  ToastController,
  LoadingController,
  AlertController,
  ModalController,
  ActionSheetController,
} from '@ionic/angular/standalone';
import { ConflictoModalComponent } from '../../../components/conflicto-modal/conflicto-modal.component';
import {
  IonHeader,
  IonToolbar,
  IonButtons,
  IonBackButton,
  IonButton,
  IonIcon,
  IonTitle,
  IonBadge,
  IonSearchbar,
  IonContent,
  IonLabel,
  IonList,
  IonItem,
  IonInfiniteScroll,
  IonInfiniteScrollContent,
  IonSkeletonText,
  IonSelect,
  IonSelectOption,
} from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { DatabaseService } from '../../../services/database.service';
import { SyncService } from '../../../services/sync.service';
import { NetworkService } from '../../../services/network.service';
import { InspeccionService } from '../../../services/inspeccion.service';
import { ApiService } from '../../../services/api.service';
import { StorageService } from '../../../services/storage.service';
import { FormsModule } from '@angular/forms';
import { Inspeccion } from '../../../models/inspeccion.model';
import { addIcons } from 'ionicons';
import { environment } from '../../../../environments/environment';
import {
  addOutline,
  syncOutline,
  searchOutline,
  cloudDoneOutline,
  cloudUploadOutline,
  cloudDownloadOutline,
  createOutline,
  calendarOutline,
  businessOutline,
  notificationsOutline,
  trashOutline,
  statsChartOutline,
  wifiOutline,
  cloudOfflineOutline,
  documentTextOutline,
  cloudDone,
  cloudUpload,
  arrowUndoOutline,
  alertCircleOutline,
  timeOutline,
  ellipsisVertical,
  closeCircle,
} from 'ionicons/icons';
import { normalizarBusqueda } from '../../../services/directorio.service';
import { ListaVaciaComponent } from '../../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../../components/lista-catalogo/aviso-sin-conexion.component';

@Component({
  selector: 'app-inspeccion-lista',
  templateUrl: './inspeccion-lista.page.html',
  styleUrls: ['./inspeccion-lista.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [
    CampoBuscableComponent,
    ListaVaciaComponent,
    AvisoSinConexionComponent,
    CommonModule,
    FormsModule,
    IonHeader,
    IonToolbar,
    IonButtons,
    IonBackButton,
    IonButton,
    IonIcon,
    IonTitle,
    IonBadge,
    IonSearchbar,
    IonContent,
    IonLabel,
    IonList,
    IonItem,
    IonInfiniteScroll,
    IonInfiniteScrollContent,
    IonSkeletonText,
    IonSelect,
    IonSelectOption,
  ],
})
export class InspeccionListaPage implements OnInit {
  inspecciones: Inspeccion[] = [];
  inspeccionesFiltradas: Inspeccion[] = [];
  inspeccionesVisibles: Inspeccion[] = [];
  sedes: any[] = [];
  /** Sedes para el filtro con buscador (ordenadas por el componente). */
  opcionesSedes: OpcionBuscable[] = [];
  searchTerm = '';
  sedeFilter: number | 'all' = 'all';
  estadoFilter: 'all' | 'Abierto' | 'Vencido' | 'Cerrado' = 'all';
  isLoadingInspecciones = false;
  private readonly pageSize = 25;
  private visibleCount = this.pageSize;
  isOnline = true; // Inicializar como true, se actualizará inmediatamente con el valor real
  syncStatus = {
    total: 0,
    sincronizados: 0,
    pendientes: 0,
    error: null as string | null,
    error_detail: null as string | null,
  };
  private syncSubscription?: Subscription;
  private networkSubscription?: Subscription;

  constructor(
    private router: Router,
    private databaseService: DatabaseService,
    private syncService: SyncService,
    private networkService: NetworkService,
    private inspeccionService: InspeccionService,
    private apiService: ApiService,
    private storageService: StorageService,
    private toastController: ToastController,
    private loadingController: LoadingController,
    private alertController: AlertController,
    private modalController: ModalController,
    private authService: AuthService,
    private actionSheetController: ActionSheetController,
  ) {
    addIcons({
      'time-outline': timeOutline,
      'ellipsis-vertical': ellipsisVertical,
      'close-circle': closeCircle,
      'add-outline': addOutline,
      'sync-outline': syncOutline,
      'search-outline': searchOutline,
      'cloud-done-outline': cloudDoneOutline,
      'cloud-upload-outline': cloudUploadOutline,
      'cloud-download-outline': cloudDownloadOutline,
      'create-outline': createOutline,
      'calendar-outline': calendarOutline,
      'business-outline': businessOutline,
      'notifications-outline': notificationsOutline,
      'trash-outline': trashOutline,
      'stats-chart-outline': statsChartOutline,
      'wifi-outline': wifiOutline,
      'cloud-offline-outline': cloudOfflineOutline,
      'cloud-done': cloudDone,
      'cloud-upload': cloudUpload,
      'arrow-undo-outline': arrowUndoOutline,
      'alert-circle-outline': alertCircleOutline,
    });
  }

  async descargarPlantilla(inspeccion: Inspeccion) {
    // Construir URL pública hacia el archivo de plantilla en el backend
    const base = (window as any).envAPI_BASE || '';
    // Fallback usando environment
    let templateUrl = '';
    try {
      // environment.apiUrl suele terminar en '/public/api/v1' o similar
      // Reemplazamos '/api/v1' por '/storage/inspecciones/template/template_inspeccion.xlsx'
      // para apuntar al archivo público en el backend
      const env = environment;
      if (env && env.apiUrl) {
        // Construir endpoint que devuelve la plantilla (backend): {apiUrl}/inspecciones/{id}/template
        templateUrl =
          env.apiUrl + '/inspecciones/' + inspeccion.local_id + '/template';
        console.log(
          '🔗 URL de plantilla construida desde environment.apiUrl:',
          templateUrl,
        );
      } else {
        templateUrl = '/storage/inspecciones/template/template_inspeccion.xlsx';
      }
    } catch (e) {
      console.warn('No se pudo resolver environment, usando ruta relativa');
      templateUrl = '/storage/inspecciones/template/template_inspeccion.xlsx';
    }

    try {
      const token = localStorage.getItem('auth_token');
      const response = await fetch(templateUrl, {
        method: 'GET',
        headers: {
          ...(token ? { Authorization: `Bearer ${token}` } : {}),
          Accept: 'application/octet-stream',
        },
      });
      if (!response.ok)
        throw new Error(`Error al descargar plantilla: ${response.status}`);
      const blob = await response.blob();
      // El servidor arma el nombre con la fecha y hora de Lima y la sede (inspeccion_2026-11-27_09-30_Chilca.xlsx).
      const nombre = this.nombreDelArchivo(response.headers.get('content-disposition'), inspeccion);
      if (Capacitor.isNativePlatform()) {
        // En la app Android el WebView no descarga archivos: se guarda y se comparte
        // (abrir con Excel, enviar por WhatsApp o correo, guardar en Drive...).
        await this.compartirArchivo(blob, nombre);
        return;
      }
      const url = window.URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = nombre;
      document.body.appendChild(a);
      a.click();
      document.body.removeChild(a);
      window.URL.revokeObjectURL(url);
    } catch (err) {
      console.error('Error al descargar plantilla:', err);
      await this.showToast('No se pudo descargar la plantilla', 'danger');
    }
  }

  private async compartirArchivo(blob: Blob, nombre: string): Promise<void> {
    const base64 = await new Promise<string>((resolve, reject) => {
      const lector = new FileReader();
      lector.onload = () => resolve(String(lector.result).split(',')[1] ?? '');
      lector.onerror = () => reject(lector.error);
      lector.readAsDataURL(blob);
    });
    const archivo = await Filesystem.writeFile({ path: nombre, data: base64, directory: Directory.Cache });
    await Share.share({ title: nombre, url: archivo.uri, dialogTitle: 'Abrir o enviar el Excel' });
  }

  async ngOnInit() {
    // Primero verificar conectividad
    await this.checkConnectivity();

    await this.loadInspecciones();
    await this.loadSyncStatus();

    // Si no hay inspecciones locales y estamos online, sincronizar automáticamente
    if (this.inspecciones.length === 0 && this.isOnline) {
      await this.sincronizarAutomatico();
    }

    this.syncSubscription = this.syncService.syncStatus$.subscribe(
      async (status: any) => {
        // Actualizar estado local con la información completa del sync
        this.syncStatus.total = status.total_registros ?? this.syncStatus.total;
        this.syncStatus.sincronizados =
          status.sincronizados ?? this.syncStatus.sincronizados;
        this.syncStatus.pendientes =
          status.pendientes ?? this.syncStatus.pendientes;
        this.syncStatus.error = status.error ?? null;
        this.syncStatus.error_detail = status.error_detail ?? null;

        // Si hubo una sincronización reciente, recargar datos locales
        if (status.lastSync) {
          await this.loadInspecciones();
          await this.loadSyncStatus();
        }
      },
    );
  }

  /**
   * Sincronización automática silenciosa para primera carga
   */
  private async sincronizarAutomatico() {
    try {
      console.log('🔄 Sincronización automática inicial...');
      await this.syncService.syncAll();
      await this.loadInspecciones();
      await this.loadSyncStatus();
      console.log('✅ Sincronización automática completada');
    } catch (error) {
      console.error('Error en sincronización automática:', error);
    }
  }

  async ionViewWillEnter() {
    await this.loadInspecciones();
    await this.loadSyncStatus();
  }

  ngOnDestroy() {
    if (this.syncSubscription) {
      this.syncSubscription.unsubscribe();
    }
    if (this.networkSubscription) {
      this.networkSubscription.unsubscribe();
    }
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }

  get esAdmin(): boolean {
    return this.authService.isAdmin();
  }

  verHistorial(inspeccion: Inspeccion) {
    this.router.navigate(['/auditoria'], { queryParams: { inspeccion: inspeccion.server_id } });
  }

  async resolverConflicto(inspeccion: any, event: Event) {
    event.stopPropagation();

    if (!this.isOnline) {
      await this.showToast('Necesitas conexión para resolver el conflicto', 'warning');
      return;
    }

    // Comparación campo por campo para decidir con conocimiento de causa.
    const modal = await this.modalController.create({
      component: ConflictoModalComponent,
      componentProps: {
        localId: inspeccion.local_id,
        numeroRegistro: inspeccion.numero_registro || 'la inspección',
      },
    });
    await modal.present();

    const { role } = await modal.onWillDismiss();
    if (role === 'mia' || role === 'servidor') {
      await this.aplicarResolucion(inspeccion.local_id, role);
    }
  }

  private async aplicarResolucion(localId: string, opcion: 'mia' | 'servidor') {
    const loading = await this.loadingController.create({ message: 'Resolviendo...' });
    await loading.present();

    try {
      const ok = await this.syncService.resolverConflicto(localId, opcion);
      await this.showToast(
        ok ? 'Conflicto resuelto' : 'No se pudo resolver. Inténtalo de nuevo.',
        ok ? 'success' : 'danger',
      );
    } finally {
      await loading.dismiss();
      await this.loadInspecciones();
    }
  }

  async loadInspecciones() {
    this.isLoadingInspecciones = true;
    try {
      this.inspecciones = await this.databaseService.getInspecciones();

      // Enriquecer con nombres de catálogos
      const empresas = await this.databaseService.getEmpresas();
      const areas = await this.databaseService.getAreas();
      this.sedes = await this.databaseService.getFundos();
      this.opcionesSedes = this.sedes.map((f: any) => ({ valor: f.id, texto: f.nombre ?? '' }));

      this.inspecciones = await Promise.all(this.inspecciones.map(async (inspeccion) => {
        const empresa = empresas.find(
          (e: any) => e.id === inspeccion.empresa_id,
        );
        const area = areas.find((a: any) => a.id === inspeccion.area_id);
        const fundo = this.sedes.find((s: any) => s.id === inspeccion.fundo_id);
        const resultados =
          inspeccion.resultados && inspeccion.resultados.length > 0
            ? inspeccion.resultados
            : inspeccion.id
              ? await this.databaseService.getResultadosByInspeccion(
                  inspeccion.id,
                )
              : [];

        return {
          ...inspeccion,
          empresa,
          area,
          fundo: inspeccion.fundo || fundo,
          resultados,
        };
      }));

      // El orden ya lo aplica DatabaseService.getInspecciones().

      this.filterInspecciones(true);
    } catch (error) {
      console.error('Error al cargar inspecciones:', error);
      await this.showToast('Error al cargar inspecciones', 'danger');
    } finally {
      this.isLoadingInspecciones = false;
    }
  }

  async loadSyncStatus() {
    this.syncStatus.total = await this.databaseService.inspecciones.count();
    this.syncStatus.pendientes = await this.databaseService.inspecciones
      .filter((i: any) => !i.synced)
      .count();
    this.syncStatus.sincronizados =
      this.syncStatus.total - this.syncStatus.pendientes;
  }

  async checkConnectivity() {
    // Obtener valor inicial inmediatamente
    this.isOnline = this.networkService.isOnline;

    // Suscribirse a cambios futuros
    this.networkSubscription = this.networkService.isOnline$.subscribe(
      (status: boolean) => {
        this.isOnline = status;
      },
    );
  }

  filterInspecciones(resetScroll: boolean = true) {
    const term = normalizarBusqueda(this.searchTerm);

    this.inspeccionesFiltradas = this.inspecciones.filter((inspeccion) => {
      const matchesTerm =
        !term ||
        [
          inspeccion.fundo?.nombre,
          (inspeccion as any).sede_otro,
          inspeccion.empresa?.name,
          inspeccion.area?.name,
          inspeccion.zona_inspeccionada,
          inspeccion.numero_registro,
          inspeccion.tipo_inspeccion,
        ].some((c) => normalizarBusqueda(c).includes(term));
      const matchesSede =
        this.sedeFilter === 'all' ||
        Number(inspeccion.fundo_id) === Number(this.sedeFilter);
      const matchesEstado =
        this.estadoFilter === 'all' ||
        this.getEstadoInspeccion(inspeccion) === this.estadoFilter;

      return matchesTerm && matchesSede && matchesEstado;
    });

    if (resetScroll) {
      this.visibleCount = this.pageSize;
    }

    this.updateVisibleInspecciones();
  }

  get hayFiltros(): boolean {
    return this.sedeFilter !== 'all' || this.estadoFilter !== 'all';
  }

  /** Línea «empresa · área» sin rellenos como «Sin área». */
  lineaEmpresaArea(inspeccion: Inspeccion): string {
    return [inspeccion.empresa?.name, inspeccion.area?.name].filter((x) => !!x).join(' · ');
  }

  /**
   * Acciones de la fila en un solo botón «⋮» (estándar de listas: área táctil grande,
   * eliminar separado y con confirmación). Abrir/editar es tocar la fila.
   */
  async acciones(inspeccion: Inspeccion, ev: Event) {
    ev.stopPropagation();
    const botones: any[] = [
      { text: 'Notificar', icon: 'notifications-outline', handler: () => { void this.enviarNotificaciones(inspeccion); } },
      { text: 'Descargar formato', icon: 'document-text-outline', handler: () => { void this.descargarPlantilla(inspeccion); } },
    ];
    if (this.esAdmin && inspeccion.server_id) {
      botones.push({ text: 'Historial de cambios', icon: 'time-outline', handler: () => this.verHistorial(inspeccion) });
    }
    if (this.hasPermission('inspecciones.delete')) {
      botones.push({ text: 'Eliminar', icon: 'trash-outline', role: 'destructive', cssClass: 'accion-eliminar', handler: () => { void this.eliminarInspeccion(inspeccion); } });
    }
    botones.push({ text: 'Cancelar', role: 'cancel' });
    const hoja = await this.actionSheetController.create({
      cssClass: 'hoja-acciones',
      header: inspeccion.fundo?.nombre || (inspeccion as any).sede_otro || 'Inspección',
      subHeader: this.formatDateTime(inspeccion.fecha_hora_inspeccion),
      buttons: botones,
    });
    await hoja.present();
  }

  clearFilters() {
    this.searchTerm = '';
    this.sedeFilter = 'all';
    this.estadoFilter = 'all';
    this.filterInspecciones();
  }

  onIonInfinite(event: any) {
    this.visibleCount += this.pageSize;
    this.updateVisibleInspecciones();
    event.target.complete();
    event.target.disabled = !this.hasMoreInspecciones();
  }

  private updateVisibleInspecciones() {
    this.inspeccionesVisibles = this.inspeccionesFiltradas.slice(
      0,
      this.visibleCount,
    );
  }

  hasMoreInspecciones(): boolean {
    return this.inspeccionesVisibles.length < this.inspeccionesFiltradas.length;
  }

  /** Vencido si algún hallazgo abierto pasó su fecha límite; Cerrado si todos están cerrados. */
  getEstadoInspeccion(inspeccion: Inspeccion): 'Abierto' | 'Vencido' | 'Cerrado' {
    const estados = (inspeccion.resultados || []).map((r: any) => estadoVisible(r));
    if (estados.includes('Vencido')) return 'Vencido';
    if (estados.length > 0 && estados.every((e) => e === 'Cerrado')) return 'Cerrado';
    return 'Abierto';
  }

  private nombreDelArchivo(disposicion: string | null, inspeccion: Inspeccion): string {
    const utf8 = /filename\*=UTF-8''([^;]+)/i.exec(disposicion ?? '');
    const simple = /filename="?([^";]+)"?/i.exec(disposicion ?? '');
    let nombre = utf8 ? decodeURIComponent(utf8[1]) : simple?.[1];
    if (!nombre) {
      // Sin la cabecera (otro origen sin exponerla): se arma igual, con la hora de Lima.
      const partes = ['inspeccion'];
      const fecha = inspeccion.fecha_hora_inspeccion ? new Date(inspeccion.fecha_hora_inspeccion) : null;
      if (fecha && !isNaN(fecha.getTime())) {
        const p: Record<string, string> = {};
        new Intl.DateTimeFormat('en-CA', {
          timeZone: 'America/Lima', year: 'numeric', month: '2-digit', day: '2-digit',
          hour: '2-digit', minute: '2-digit', hour12: false,
        }).formatToParts(fecha).forEach((x) => (p[x.type] = x.value));
        const hora = p['hour'] === '24' ? '00' : p['hour'];
        partes.push(`${p['year']}-${p['month']}-${p['day']}`, `${hora}-${p['minute']}`);
      } else {
        partes.push(String(inspeccion.server_id ?? inspeccion.id ?? 'plantilla'));
      }
      if (inspeccion.fundo?.nombre) partes.push(inspeccion.fundo.nombre.trim());
      nombre = partes.join('_') + '.xlsx';
    }
    return nombre.replace(/[\\/:*?"<>|]/g, '_');
  }

  async nuevaInspeccion() {
    this.router.navigate(['/inspecciones/form']);
  }

  async editarInspeccion(inspeccion: Inspeccion) {
    const id = inspeccion.id || inspeccion.local_id;
    this.router.navigate(['/inspecciones/form', id]);
  }

  async sincronizar() {
    if (!this.isOnline) {
      await this.showToast('Debes estar conectado para sincronizar', 'warning');
      return;
    }
    const loading = await this.loadingController.create({
      message: 'Sincronizando...',
    });
    await loading.present();

    try {
      // Manual: descarga todo, por si el usuario detecta datos desactualizados.
      const result: any = await this.syncService.syncAll({ completa: true });

      if (result && result.success) {
        await this.showToast('Sincronización completa', 'success');
      } else {
        // Mensajes segmentados según el tipo de fallo (agradar al usuario)
        const raw = (result?.message || '').toString();
        const lower = raw.toLowerCase();

        let mensajeUsuario = 'No se pudo completar la sincronización';

        if (
          lower.includes('no hay conexión') ||
          lower.includes('sin conexión')
        ) {
          mensajeUsuario = 'Sin conexión a internet';
        } else if (lower.includes('timeout') || lower.includes('tiemp')) {
          mensajeUsuario = 'La conexión tardó demasiado. Intenta nuevamente';
        } else if (
          lower.includes('network') ||
          lower.includes('failed to fetch')
        ) {
          mensajeUsuario = 'Error de conexión con el servidor';
        } else if (
          lower.includes('401') ||
          lower.includes('unauthorized') ||
          lower.includes('no autenticado')
        ) {
          mensajeUsuario =
            'Sesión expirada. Por favor inicia sesión nuevamente';
        } else if (lower.includes('500') || lower.includes('server')) {
          mensajeUsuario = 'Error en el servidor. Intenta más tarde';
        } else if (raw && raw.length > 0) {
          // Mensaje genérico desde el servidor
          mensajeUsuario = raw;
        }

        await this.showToast(mensajeUsuario, 'danger');
        // `syncService.syncAll()` ya actualiza `syncStatus.error` y `error_detail`,
        // por lo que el banner y el botón "Ver detalles" se activarán automáticamente.
      }

      await this.loadInspecciones();
      await this.loadSyncStatus();
    } catch (error) {
      console.error('Error al sincronizar:', error);
      await this.showToast('Error en la sincronización', 'danger');
    } finally {
      await loading.dismiss();
    }
  }

  getEstadoChip(inspeccion: Inspeccion): {
    color: string;
    text: string;
    icon?: string;
  } {
    if (inspeccion.synced) {
      return {
        color: 'success',
        text: 'Sincronizado',
        icon: 'cloud-done-outline',
      };
    }
    return {
      color: 'warning',
      text: 'Pendiente',
      icon: 'cloud-upload-outline',
    };
  }

  formatDate(date?: string): string {
    return formatoFecha(date);
  }

  /** Fecha y hora (guardada en UTC) en la zona horaria elegida en la cabecera. */
  formatDateTime(datetime?: string): string {
    return formatoFechaHora(datetime);
  }

  async enviarNotificaciones(inspeccion: Inspeccion) {
    if (!this.isOnline) {
      await this.showToast(
        'Debes estar conectado para enviar notificaciones',
        'warning',
      );
      return;
    }

    if (!inspeccion.synced) {
      await this.showToast(
        'La inspección debe estar sincronizada antes de enviar notificaciones',
        'warning',
      );
      return;
    }

    // Historial de avisos (a quién, a qué correo, puesto, rol, hora) y botón para enviarlos.
    const modal = await this.modalController.create({
      component: AvisosInspeccionComponent,
      componentProps: { localId: inspeccion.local_id },
    });
    await modal.present();
  }

  async undoDeleteInspeccion(inspeccion: Inspeccion) {
    try {
      await this.storageService.unmarkInspeccionAsDeleted(inspeccion.local_id);
      await this.loadInspecciones();
      await this.loadSyncStatus();
      await this.showToast('Eliminación deshecha', 'success');
    } catch (error) {
      console.error('Error al deshacer eliminación:', error);
      await this.showToast('No se pudo deshacer eliminación', 'danger');
    }
  }

  async eliminarInspeccion(inspeccion: Inspeccion) {
    const alert = await this.alertController.create({
      header: 'Eliminar inspección',
      message: `¿Eliminar la inspección de ${inspeccion.fundo?.nombre || (inspeccion as any).sede_otro || 'sede sin nombre'} del ${this.formatDateTime(inspeccion.fecha_hora_inspeccion)}? Podrás deshacerlo mientras no se sincronice.`,
      buttons: [
        {
          text: 'Cancelar',
          role: 'cancel',
        },
        {
          text: 'Eliminar',
          role: 'destructive',
          handler: async () => {
            await this.eliminarInspeccionConfirmado(inspeccion);
          },
        },
      ],
    });

    await alert.present();
  }

  async verDetallesError() {
    // Texto plano: Ionic no interpreta HTML en los mensajes (antes se veía la etiqueta <div>).
    const conError = this.inspecciones.filter((i: any) => i.sync_error);
    const lineas = conError.map(
      (i: any) =>
        `• ${i.numero_registro || 'Sin número'}: ${i.sync_error}` +
        (i.sync_conflict ? ' Pulsa "Resolver" en la inspección para elegir qué versión conservar.' : ''),
    );
    const detail =
      lineas.length > 0
        ? [this.syncStatus.error ?? 'Algunas inspecciones no se sincronizaron.', '', ...lineas].join('\n')
        : this.syncStatus.error || 'Sin detalles disponibles';

    const alert = await this.alertController.create({
      header: 'Error de sincronización',
      cssClass: 'alerta-detalle',
      message: detail,
      buttons: [
        {
          text: 'Copiar',
          handler: async () => {
            try {
              await navigator.clipboard.writeText(detail);
            } catch (e) {
              console.warn('No se pudo copiar al portapapeles', e);
            }
          },
        },
        {
          text: 'Cerrar',
          role: 'cancel',
        },
      ],
    });

    await alert.present();
  }

  private async eliminarInspeccionConfirmado(inspeccion: Inspeccion) {
    try {
      // Si estamos online y la inspección ya fue sincronizada, intentar borrar en servidor
      if (this.isOnline && inspeccion.synced) {
        try {
          // Usar endpoint de sync para eliminar por local_id (se agregó en backend)
          await this.apiService.post('/sync/inspecciones/delete', {
            local_id: inspeccion.local_id,
          });

          // Eliminar localmente (usar id de IndexedDB)
          if (inspeccion.id) {
            await this.databaseService.inspecciones.delete(inspeccion.id);
          } else {
            // Si no tenemos id de indexeddb, buscar por local_id
            const local = await this.databaseService.inspecciones
              .where('local_id')
              .equals(inspeccion.local_id)
              .first();
            if (local && local.id) {
              await this.databaseService.inspecciones.delete(local.id);
            }
          }
          await this.loadInspecciones();
          await this.loadSyncStatus();
          await this.showToast('Inspección eliminada', 'success');
          return;
        } catch (apiErr) {
          console.warn(
            'No se pudo eliminar en servidor, marcando para eliminar',
            apiErr,
          );
          // Caeremos al flujo de marcar como eliminada localmente
        }
      }

      // Si estamos offline o la eliminación en servidor falló, marcar como eliminada para sincronizar luego
      await this.storageService.markInspeccionAsDeleted(inspeccion.local_id);
      await this.loadInspecciones();
      await this.loadSyncStatus();
      await this.showToast(
        'Inspección marcada para eliminación (pendiente de sincronización)',
        'warning',
      );
    } catch (error) {
      console.error('Error al eliminar inspección:', error);
      await this.showToast('Error al eliminar inspección', 'danger');
    }
  }

  private async showToast(
    message: string,
    color: string = 'dark',
    duration: number = 3000,
  ) {
    const toast = await this.toastController.create({
      message,
      duration,
      position: 'bottom',
      color,
    });
    await toast.present();
  }
}

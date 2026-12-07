import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule, Router } from '@angular/router';
import {
  IonContent,
  IonHeader,
  IonTitle,
  IonToolbar,
  IonButtons,
  IonBackButton,
  IonList,
  IonItem,
  IonLabel,
  IonBadge,
  IonSearchbar,
  IonButton,
  IonIcon,
  IonFab,
  IonFabButton,
  IonSelect,
  IonSelectOption,
  IonRefresher,
  IonRefresherContent,
  IonSpinner,
  IonInfiniteScroll,
  IonInfiniteScrollContent,
  IonProgressBar,
  AlertController,
  ToastController,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import {
  add,
  sync,
  search,
  filterOutline,
  personOutline,
  briefcaseOutline,
  businessOutline,
  checkmarkCircle,
  closeCircle,
  warning,
  pencilOutline,
  eyeOutline,
  mailOutline,
} from 'ionicons/icons';
import { Personal, Empresa, Area, Cargo } from '../../models/catalogo.model';
import { ApiService } from '../../services/api.service';
import { StorageService } from '../../services/storage.service';
import { AuthService } from '../../services/auth.service';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../components/lista-catalogo/aviso-sin-conexion.component';
import { cumpleFiltroCorreo, esCorporativo, FiltroCorreo } from '../../services/correo-persona.service';
import { normalizarBusqueda } from '../../services/directorio.service';
import {
  AccesoPersonal,
  AccesoPersonalService,
  COLOR_ACCESO,
  EstadoAcceso,
  ETIQUETA_ACCESO,
} from '../../services/acceso-personal.service';

@Component({
  selector: 'app-personal-lista',
  templateUrl: './personal-lista.page.html',
  styleUrls: ['./personal-lista.page.scss'],
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterModule,
    IonContent,
    IonHeader,
    IonTitle,
    IonToolbar,
    IonButtons,
    IonBackButton,
    IonList,
    IonItem,
    IonLabel,
    IonBadge,
    IonSearchbar,
    IonButton,
    IonIcon,
    IonFab,
    IonFabButton,
    IonSelect,
    IonSelectOption,
    IonRefresher,
    IonRefresherContent,
    IonSpinner,
    IonInfiniteScroll,
    IonInfiniteScrollContent,
    IonProgressBar,
    ListaVaciaComponent,
    AvisoSinConexionComponent,
  ],
})
export class PersonalListaPage implements OnInit {
  personal: Personal[] = [];
  personalFiltrado: Personal[] = [];
  personalMostrado: Personal[] = []; // Solo lo que se muestra

  // Paginación virtual
  pageSize: number = 50; // Mostrar 50 a la vez
  currentPage: number = 0;
  empresas: Empresa[] = [];
  areas: Area[] = [];
  cargos: Cargo[] = [];

  // Filtros
  searchTerm: string = '';
  empresaFilter: number | null = null;
  areaFilter: number | null = null;
  cargoFilter: number | null = null;
  estadoFilter: string = 'activo'; // activo, cesado, todos
  correoFilter: FiltroCorreo = 'todos';
  readonly esCorporativo = esCorporativo;

  /** Acceso al sistema por persona (vacío sin conexión: no se muestra la marca ni el filtro). */
  accesos = new Map<number, AccesoPersonal>();
  accesoFilter: EstadoAcceso | 'todos' = 'todos';
  readonly etiquetaAcceso = ETIQUETA_ACCESO;
  readonly colorAcceso = COLOR_ACCESO;

  /** Marca de la lista: solo con acceso, pendiente o sin acceso (los demás ya se ven en su correo). */
  accesoDe(p: Personal): AccesoPersonal | null {
    const a = this.accesos.get(p.id!);
    return a && (a.estado === 'con_acceso' || a.estado === 'pendiente' || a.estado === 'sin_acceso') ? a : null;
  }

  loading: boolean = false;
  syncing: boolean = false;

  // Estado de sincronización inline
  syncMessage: string = '';
  syncProgress: number = 0; // 0 a 1
  syncError: string = '';
  syncSuccess: string = '';

  get puedeSincronizarPersonal(): boolean {
    return this.authService.hasPermission('personal.sync');
  }

  constructor(
    private apiService: ApiService,
    private storageService: StorageService,
    private authService: AuthService,
    private accesoPersonal: AccesoPersonalService,
    private router: Router,
    private alertController: AlertController,
    private toastController: ToastController,
  ) {
    addIcons({
      add,
      sync,
      search,
      filterOutline,
      personOutline,
      briefcaseOutline,
      businessOutline,
      checkmarkCircle,
      closeCircle,
      warning,
      pencilOutline,
      eyeOutline,
      mailOutline,
    });
  }

  ngOnInit() {}

  /**
   * Ionic reutiliza la página al volver del formulario, así que se recarga en cada entrada:
   * primero la copia local (al instante) y luego la del servidor, para ver también lo que se
   * creó o cambió en otro dispositivo.
   */
  async ionViewWillEnter() {
    await this.loadData();
    await this.actualizarDesdeServidor();
    await this.cargarAccesos();
  }

  private async cargarAccesos() {
    this.accesos = await this.accesoPersonal.estados();
    if (this.accesos.size === 0) this.accesoFilter = 'todos';
    this.applyFilters();
  }

  private actualizandoDesdeServidor = false;

  /** Reemplaza la copia local por la del servidor. Sin conexión, se queda con la local. */
  async actualizarDesdeServidor(): Promise<boolean> {
    if (this.actualizandoDesdeServidor || !navigator.onLine) return false;
    this.actualizandoDesdeServidor = true;
    try {
      const response = await this.apiService.getPersonal();
      if (!Array.isArray(response?.data)) return false;
      await this.storageService.clearPersonal();
      await this.storageService.savePersonal(response.data);
      this.personal = response.data;
      this.applyFilters();
      return true;
    } catch (error) {
      console.warn('No se pudo actualizar el personal desde el servidor:', error);
      return false;
    } finally {
      this.actualizandoDesdeServidor = false;
    }
  }

  /**
   * Cargar datos desde IndexedDB
   */
  async loadData() {
    try {
      this.loading = true;

      // Cargar catálogos
      const catalogos = await this.storageService.getCatalogos();
      if (catalogos) {
        this.empresas = catalogos.empresas || [];
        this.areas = catalogos.areas || [];
        this.cargos = catalogos.cargos || [];
      }

      // Cargar personal desde IndexedDB
      this.personal = await this.storageService.getAllPersonal();

      // Si no hay personal en IndexedDB, cargar desde API
      if (this.personal.length === 0) {
        console.log('No hay personal en IndexedDB, cargando desde API...');
        await this.loadFromApi();
      } else {
        this.applyFilters();
      }
    } catch (error) {
      console.error('Error cargando personal:', error);
      this.showToast('Error al cargar datos', 'danger');
    } finally {
      this.loading = false;
    }
  }

  /**
   * Cargar personal desde API
   */
  async loadFromApi() {
    try {
      const response = await this.apiService.getPersonal();

      if (response.data && Array.isArray(response.data)) {
        // Guardar en IndexedDB
        await this.storageService.savePersonal(response.data);

        // Actualizar lista local
        this.personal = response.data;
        this.applyFilters();

        console.log(`✓ ${response.data.length} registros de personal cargados`);
      }
    } catch (error) {
      console.error('Error cargando desde API:', error);
      this.showToast('Error al cargar personal desde el servidor', 'warning');
    }
  }

  /**
   * Aplicar filtros al personal
   */
  applyFilters() {
    let filtered = [...this.personal];

    // Filtro por estado
    if (this.estadoFilter === 'activo') {
      filtered = filtered.filter((p) => !p.cesado);
    } else if (this.estadoFilter === 'cesado') {
      filtered = filtered.filter((p) => p.cesado);
    }

    filtered = filtered.filter((p) => cumpleFiltroCorreo(p.correo_empresa, this.correoFilter));
    if (this.accesoFilter !== 'todos') {
      filtered = filtered.filter((p) => this.accesos.get(p.id!)?.estado === this.accesoFilter);
    }

    // Filtro por empresa
    if (this.empresaFilter) {
      filtered = filtered.filter((p) => p.empresa_id === this.empresaFilter);
    }

    // Filtro por área
    if (this.areaFilter) {
      filtered = filtered.filter((p) => p.area_id === this.areaFilter);
    }

    // Filtro por cargo
    if (this.cargoFilter) {
      filtered = filtered.filter((p) => p.cargo_id === this.cargoFilter);
    }

    // Filtro por búsqueda
    if (this.searchTerm.trim()) {
      // Sin distinguir tildes ni mayúsculas: «lucia» encuentra «Lucía».
      const term = normalizarBusqueda(this.searchTerm);
      filtered = filtered.filter((p) =>
        [p.name, p.dni, p.correo_empresa].some((c) => normalizarBusqueda(c).includes(term)),
      );
    }

    this.personalFiltrado = filtered;

    // Resetear paginación y cargar primera página
    this.currentPage = 0;
    this.loadNextPage(true);
  }

  /**
   * Cargar siguiente página (paginación virtual)
   */
  loadNextPage(reset: boolean = false) {
    if (reset) {
      this.personalMostrado = [];
      this.currentPage = 0;
    }

    const start = this.currentPage * this.pageSize;
    const end = start + this.pageSize;
    const nextBatch = this.personalFiltrado.slice(start, end);

    if (reset) {
      this.personalMostrado = nextBatch;
    } else {
      this.personalMostrado = [...this.personalMostrado, ...nextBatch];
    }

    this.currentPage++;
  }

  /**
   * Manejar evento de scroll infinito
   */
  onIonInfinite(event: any) {
    const start = this.currentPage * this.pageSize;

    if (start < this.personalFiltrado.length) {
      this.loadNextPage();
      setTimeout(() => event.target.complete(), 300);
    } else {
      event.target.complete();
    }
  }

  /**
   * Limpiar filtros
   */
  clearFilters() {
    this.searchTerm = '';
    this.empresaFilter = null;
    this.areaFilter = null;
    this.cargoFilter = null;
    this.estadoFilter = 'activo';
    this.correoFilter = 'todos';
    this.accesoFilter = 'todos';
    this.applyFilters();
  }

  /**
   * Sincronizar desde API externa
   */
  async syncFromExternalApi() {
    const alert = await this.alertController.create({
      header: 'Confirmar Sincronización',
      message:
        '¿Desea sincronizar el personal desde el API externa? Esto puede tomar varios minutos.',
      buttons: [
        {
          text: 'Cancelar',
          role: 'cancel',
        },
        {
          text: 'Sincronizar',
          role: 'confirm',
        },
      ],
    });

    await alert.present();
    const { role } = await alert.onDidDismiss();

    if (role === 'confirm') {
      await this.performSync();
    }
  }

  /**
   * Realizar sincronización directa (con barra de progreso inline)
   */
  async performSync() {
    // Resetear estado
    this.syncError = '';
    this.syncSuccess = '';
    this.syncMessage = 'Sincronizando con API externa...';
    this.syncProgress = 0;
    this.syncing = true;

    try {
      // Paso 1: Sincronizar desde API externa (~20s)
      this.syncProgress = 0.1;
      let externoNoDisponible = false;
      let response: any;
      try {
        response = await this.apiService.syncPersonalFromExternalApi();
      } catch (error: any) {
        // 501: este servidor todavía no sincroniza con el sistema externo. Aun así se descarga
        // la lista del servidor, para ver lo creado o cambiado en otros dispositivos.
        if (error?.status !== 501) throw error;
        externoNoDisponible = true;
        response = { success: true };
      }

      if (response && response.success) {
        // Paso 2: Descargar datos actualizados por lotes
        this.syncMessage = 'Descargando datos actualizados...';
        this.syncProgress = 0.5;

        try {
          const personalData = await this.apiService.getPersonal(
            undefined,
            (loaded, total) => {
              // Progreso de 0.5 a 0.9 durante la descarga
              const downloadProgress = total > 0 ? loaded / total : 0;
              this.syncProgress = 0.5 + downloadProgress * 0.4;
              this.syncMessage = `Descargando personal: ${loaded} de ${total}...`;
            },
          );

          this.syncMessage = 'Guardando en almacenamiento local...';
          this.syncProgress = 0.9;
          await this.storageService.clearPersonal();
          if (personalData.data && personalData.data.length > 0) {
            await this.storageService.savePersonal(personalData.data);
          }
          await this.loadData();
        } catch (reloadError) {
          console.error('Error recargando datos post-sync:', reloadError);
          this.syncError =
            'Sincronización exitosa, pero hubo un error al actualizar la lista. Use pull-to-refresh.';
        }

        this.syncProgress = 1;

        // Mostrar resultado con estadísticas
        const stats = response.stats;
        this.syncSuccess = externoNoDisponible
          ? '✓ Lista actualizada desde el servidor. La sincronización con el sistema de personal externo aún no está disponible.'
          : stats
          ? `✓ Sincronización completada: ${stats.nuevos || 0} nuevos, ${stats.actualizados || 0} actualizados, ${stats.cesados || 0} cesados`
          : '✓ ' + (response.message || 'Sincronización completada');
        this.syncMessage = '';

        // Auto-ocultar mensaje de éxito después de 8 segundos
        setTimeout(() => {
          this.syncSuccess = '';
          this.syncProgress = 0;
        }, 8000);
      } else {
        this.syncProgress = 0;
        this.syncError = response?.message || 'Error en la sincronización';
        this.syncMessage = '';
      }
    } catch (error: any) {
      console.error('Error sincronizando:', error);
      this.syncProgress = 0;
      this.syncMessage = '';

      if (
        error?.status === 401 ||
        error?.error?.message?.includes('Unauthenticated')
      ) {
        this.syncError = 'Sesión expirada. Por favor inicie sesión nuevamente.';
      } else if (error?.status === 409) {
        this.syncError =
          'Ya hay una sincronización en curso. Por favor espere.';
      } else if (error?.error?.message) {
        this.syncError = error.error.message;
      } else if (error?.message) {
        this.syncError = error.message;
      } else {
        this.syncError = 'Error al sincronizar personal';
      }
    } finally {
      this.syncing = false;
    }
  }

  /**
   * Cerrar mensaje de error/éxito de sincronización
   */
  dismissSyncMessage() {
    this.syncError = '';
    this.syncSuccess = '';
    this.syncMessage = '';
    this.syncProgress = 0;
  }

  /**
   * Refrescar datos (pull to refresh)
   */
  async handleRefresh(event: any) {
    try {
      // Cargar desde servidor por lotes
      const response = await this.apiService.getPersonal();

      if (response.data) {
        // Guardar en IndexedDB
        await this.storageService.clearPersonal();
        await this.storageService.savePersonal(response.data);

        // Recargar lista
        await this.loadData();

        this.showToast(
          `${response.data.length} registros actualizados`,
          'success',
        );
      }
    } catch (error) {
      console.error('Error refrescando:', error);
      this.showToast('Error al actualizar datos', 'danger');
    } finally {
      event.target.complete();
    }
  }

  /**
   * Obtener nombre de empresa
   */
  getEmpresaNombre(empresaId: number | undefined): string {
    if (!empresaId) return '-';
    const empresa = this.empresas.find((e) => e.id === empresaId);
    return empresa?.name || '-';
  }

  /**
   * Obtener nombre de área
   */
  getAreaNombre(areaId: number): string {
    const area = this.areas.find((a) => a.id === areaId);
    return area?.name || '-';
  }

  /**
   * Obtener nombre de cargo
   */
  getCargoNombre(cargoId: number | undefined): string {
    if (!cargoId) return '-';
    const cargo = this.cargos.find((c) => c.id === cargoId);
    return cargo?.name || '-';
  }

  /** La fila abre la ficha: editable con personal.update; si no, la misma ficha en solo lectura. */
  abrir(personal: Personal) {
    const ruta = this.authService.hasPermission('personal.update') ? '/personal/editar' : '/personal/detalle';
    this.router.navigate([ruta, personal.id]);
  }

  get puedeCrear(): boolean {
    return this.authService.hasPermission('personal.create');
  }

  get hayFiltros(): boolean {
    return (
      this.estadoFilter !== 'activo' ||
      this.correoFilter !== 'todos' ||
      this.accesoFilter !== 'todos' ||
      !!this.empresaFilter ||
      !!this.areaFilter ||
      !!this.cargoFilter
    );
  }

  /**
   * Ir a formulario de nuevo personal
   */
  nuevoPersonal() {
    this.router.navigate(['/personal/nuevo']);
  }

  /**
   * Mostrar toast
   */
  async showToast(message: string, color: string = 'dark') {
    const toast = await this.toastController.create({
      message,
      duration: 3000,
      position: 'bottom',
      color,
    });
    await toast.present();
  }
}

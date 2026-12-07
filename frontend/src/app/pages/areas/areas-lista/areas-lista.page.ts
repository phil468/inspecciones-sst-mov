import { Component, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ToastController, LoadingController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { DatabaseService } from '../../../services/database.service';
import { ApiService } from '../../../services/api.service';
import { AuthService } from '../../../services/auth.service';
import { NetworkService } from '../../../services/network.service';
import { Area, Empresa } from '../../../models/catalogo.model';
import { addIcons } from 'ionicons';
import { add, closeCircle, cloudDownloadOutline } from 'ionicons/icons';
import { ListaVaciaComponent } from '../../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../../components/lista-catalogo/aviso-sin-conexion.component';
import { estaActivo, filtrarCatalogo, FiltroEstado } from '../../../components/lista-catalogo/filtro-catalogo';

/**
 * Lista de áreas (estándar de catálogos: la fila abre la ficha). El estado se cambia en la ficha:
 * el interruptor que había en cada fila cambiaba datos con un roce al desplazarse.
 */
@Component({
  selector: 'app-areas-lista',
  templateUrl: './areas-lista.page.html',
  styleUrls: ['./areas-lista.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class AreasListaPage {
  areas: Area[] = [];
  areasFiltradas: Area[] = [];
  empresas: Empresa[] = [];
  searchTerm = '';
  empresaFiltro: number | null = null;
  estadoFilter: FiltroEstado = 'activo';
  loading = false;
  readonly activa = (a: Area) => estaActivo((a as any).activo);

  constructor(
    private router: Router,
    private databaseService: DatabaseService,
    private apiService: ApiService,
    private authService: AuthService,
    private networkService: NetworkService,
    private toastController: ToastController,
    private loadingController: LoadingController,
  ) {
    addIcons({ add, closeCircle, cloudDownloadOutline });
  }

  async ionViewWillEnter() {
    await this.loadEmpresas();
    await this.loadAreas();
  }

  async recargar(ev: any) {
    await this.loadAreas();
    ev?.target?.complete();
  }

  /** Crea las áreas que usa el personal vigente del directorio (.31) y aún no están en el catálogo. */
  async actualizarDesdeDirectorio() {
    const loading = await this.loadingController.create({ message: 'Consultando el directorio...' });
    await loading.present();
    try {
      const r: any = await this.apiService.post('/directorio/importar-catalogos', {
        catalogo: 'areas',
        empresa_id: this.empresaFiltro ?? undefined,
      });
      await loading.dismiss();
      await this.showToast(r?.message || 'Catálogo actualizado', 'success');
      await this.loadAreas();
    } catch (error: any) {
      await loading.dismiss();
      await this.showToast(error?.message || 'No se pudo consultar el directorio', 'danger');
    }
  }

  async loadEmpresas() {
    try {
      this.empresas = await this.databaseService.getEmpresas();
      if (await this.networkService.getCurrentStatus()) {
        const response = await this.apiService.get<{ success: boolean; data: Empresa[] }>('/empresas');
        if (response.success) this.empresas = response.data;
      }
    } catch (error: any) {
      console.error('Error al cargar empresas:', error);
    }
  }

  async loadAreas() {
    this.loading = true;
    try {
      // Primero la copia local; con conexión se refresca desde la API.
      this.areas = await this.databaseService.getAreas();
      this.filtrar();
      if (await this.networkService.getCurrentStatus()) {
        const response = await this.apiService.get<{ success: boolean; data: Area[] }>('/areas?solo_activas=false');
        if (response.success) {
          this.areas = response.data;
          this.databaseService.invalidarVersionesCatalogos();
          await this.databaseService.areas.clear();
          await this.databaseService.areas.bulkAdd(this.areas);
          this.filtrar();
        }
      }
    } catch (error: any) {
      console.error('Error al cargar áreas:', error);
      await this.showToast('Error al cargar áreas: ' + error.message, 'danger');
    } finally {
      this.loading = false;
    }
  }

  filtrar() {
    const deEmpresa = this.empresaFiltro ? this.areas.filter((a) => a.empresa_id === this.empresaFiltro) : this.areas;
    this.areasFiltradas = filtrarCatalogo(
      deEmpresa,
      this.searchTerm,
      (a) => [a.name, a.centro_costo, this.getNombreEmpresa(a.empresa_id)],
      this.estadoFilter,
      this.activa,
    );
  }

  limpiarFiltros() {
    this.empresaFiltro = null;
    this.estadoFilter = 'activo';
    this.filtrar();
  }

  getNombreEmpresa(empresaId: number): string {
    return this.empresas.find((e) => e.id === empresaId)?.name ?? '';
  }

  nuevaArea() {
    this.router.navigate(['/areas/form']);
  }

  abrir(area: Area) {
    this.router.navigate(['/areas/form', area.id]);
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }

  private async showToast(message: string, color: string = 'dark') {
    const toast = await this.toastController.create({ message, duration: 3000, position: 'bottom', color });
    await toast.present();
  }
}

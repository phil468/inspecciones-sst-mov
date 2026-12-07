import { Component, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { LoadingController, ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { StorageService } from '../../services/storage.service';
import { NetworkService } from '../../services/network.service';
import { addIcons } from 'ionicons';
import { add, cloudDownloadOutline } from 'ionicons/icons';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../components/lista-catalogo/aviso-sin-conexion.component';
import { estaActivo, filtrarCatalogo, FiltroEstado } from '../../components/lista-catalogo/filtro-catalogo';

/** Lista de sedes (estándar de catálogos: la fila abre la ficha; eliminar está en la ficha). */
@Component({
  selector: 'app-fundos-lista',
  templateUrl: './fundos-lista.page.html',
  styleUrls: ['./fundos-lista.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class FundosListaPage {
  fundos: any[] = [];
  fundosFiltrados: any[] = [];
  searchTerm = '';
  estadoFilter: FiltroEstado = 'activo';
  loading = false;
  readonly activo = (f: any) => estaActivo(f.activo);

  constructor(
    private router: Router,
    private apiService: ApiService,
    private authService: AuthService,
    private storageService: StorageService,
    private networkService: NetworkService,
    private toastController: ToastController,
    private loadingCtrl: LoadingController,
  ) {
    addIcons({ add, cloudDownloadOutline });
  }

  async ionViewWillEnter() {
    await this.loadFundos();
  }

  async recargar(ev: any) {
    await this.loadFundos();
    ev?.target?.complete();
  }

  async loadFundos() {
    this.loading = true;
    try {
      // 1. Copia local primero (offline-first)
      this.fundos = await this.storageService.getFundos();
      this.filtrar();

      // 2. Con conexión, actualizar desde la API
      if (await this.networkService.getCurrentStatus()) {
        try {
          const response = await this.apiService.get<any>('/fundos');
          if (response.data) {
            await this.storageService.updateFundos(response.data);
            this.fundos = response.data;
            this.filtrar();
          }
        } catch (apiError) {
          console.warn('Error al actualizar desde API, usando datos locales:', apiError);
        }
      }
    } catch (error) {
      console.error('Error al cargar sedes:', error);
      this.showToast('Error al cargar sedes', 'danger');
    } finally {
      this.loading = false;
    }
  }

  filtrar() {
    this.fundosFiltrados = filtrarCatalogo(
      this.fundos,
      this.searchTerm,
      (f) => [f.nombre, f.ubicacion],
      this.estadoFilter,
      this.activo,
    );
  }

  /** Crea las sedes que usa el personal vigente del directorio (.31) y aún no están en el catálogo. */
  async actualizarDesdeDirectorio() {
    const loading = await this.loadingCtrl.create({ message: 'Consultando el directorio...' });
    await loading.present();
    try {
      const r: any = await this.apiService.post('/directorio/importar-catalogos', { catalogo: 'sedes' });
      await loading.dismiss();
      await this.showToast(r?.message || 'Catálogo actualizado', 'success');
      await this.loadFundos();
    } catch (error: any) {
      await loading.dismiss();
      await this.showToast(error?.message || 'No se pudo consultar el directorio', 'danger');
    }
  }

  nuevoFundo() {
    this.router.navigate(['/fundos/nuevo']);
  }

  abrir(fundo: any) {
    this.router.navigate(['/fundos/editar', fundo.id]);
  }

  async showToast(message: string, color: string) {
    const toast = await this.toastController.create({ message, duration: 3000, position: 'bottom', color });
    await toast.present();
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }
}

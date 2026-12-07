import { Component, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { StorageService } from '../../services/storage.service';
import { NetworkService } from '../../services/network.service';
import { addIcons } from 'ionicons';
import { add } from 'ionicons/icons';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../components/lista-catalogo/aviso-sin-conexion.component';
import { estaActivo, filtrarCatalogo, FiltroEstado } from '../../components/lista-catalogo/filtro-catalogo';

/** Lista de campañas (estándar de catálogos: la fila abre la ficha; eliminar está en la ficha). */
@Component({
  selector: 'app-campanias-lista',
  templateUrl: './campanias-lista.page.html',
  styleUrls: ['./campanias-lista.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class CampaniasListaPage {
  campanias: any[] = [];
  campaniasFiltradas: any[] = [];
  searchTerm = '';
  estadoFilter: FiltroEstado = 'activo';
  loading = false;
  readonly activa = (c: any) => estaActivo(c.activo);

  constructor(
    private router: Router,
    private apiService: ApiService,
    private authService: AuthService,
    private storageService: StorageService,
    private networkService: NetworkService,
    private toastController: ToastController,
  ) {
    addIcons({ add });
  }

  async ionViewWillEnter() {
    await this.loadCampanias();
  }

  async recargar(ev: any) {
    await this.loadCampanias();
    ev?.target?.complete();
  }

  async loadCampanias() {
    this.loading = true;
    try {
      // 1. Copia local primero (offline-first)
      this.campanias = await this.storageService.getCampanias();
      this.filtrar();

      // 2. Con conexión, actualizar desde la API
      if (await this.networkService.getCurrentStatus()) {
        try {
          const response = await this.apiService.get<any>('/campanias');
          if (response.data) {
            await this.storageService.updateCampanias(response.data);
            this.campanias = response.data;
            this.filtrar();
          }
        } catch (apiError) {
          console.warn('Error al actualizar desde API, usando datos locales:', apiError);
        }
      }
    } catch (error) {
      console.error('Error al cargar campañas:', error);
      this.showToast('Error al cargar campañas', 'danger');
    } finally {
      this.loading = false;
    }
  }

  filtrar() {
    this.campaniasFiltradas = filtrarCatalogo(
      this.campanias,
      this.searchTerm,
      (c) => [c.nombre, c.descripcion],
      this.estadoFilter,
      this.activa,
    );
  }

  nuevaCampania() {
    this.router.navigate(['/campanias/nuevo']);
  }

  abrir(campania: any) {
    this.router.navigate(['/campanias/editar', campania.id]);
  }

  async showToast(message: string, color: string) {
    const toast = await this.toastController.create({ message, duration: 3000, position: 'bottom', color });
    await toast.present();
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }
}

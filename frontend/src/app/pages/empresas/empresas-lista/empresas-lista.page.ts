import { Component, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { DatabaseService } from '../../../services/database.service';
import { ApiService } from '../../../services/api.service';
import { AuthService } from '../../../services/auth.service';
import { NetworkService } from '../../../services/network.service';
import { Empresa } from '../../../models/catalogo.model';
import { addIcons } from 'ionicons';
import { add } from 'ionicons/icons';
import { ListaVaciaComponent } from '../../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../../components/lista-catalogo/aviso-sin-conexion.component';
import { estaActivo, filtrarCatalogo, FiltroEstado } from '../../../components/lista-catalogo/filtro-catalogo';

/** Lista de empresas (estándar de catálogos: la fila abre la ficha; eliminar está en la ficha). */
@Component({
  selector: 'app-empresas-lista',
  templateUrl: './empresas-lista.page.html',
  styleUrls: ['./empresas-lista.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class EmpresasListaPage {
  empresas: Empresa[] = [];
  empresasFiltradas: Empresa[] = [];
  searchTerm = '';
  estadoFilter: FiltroEstado = 'activo';
  loading = false;
  readonly activa = (e: Empresa) => estaActivo((e as any).activo);

  constructor(
    private router: Router,
    private databaseService: DatabaseService,
    private apiService: ApiService,
    private authService: AuthService,
    private networkService: NetworkService,
    private toastController: ToastController,
  ) {
    addIcons({ add });
  }

  async ionViewWillEnter() {
    await this.loadEmpresas();
  }

  async recargar(ev: any) {
    await this.loadEmpresas();
    ev?.target?.complete();
  }

  async loadEmpresas() {
    this.loading = true;
    try {
      // Primero la copia local; con conexión se refresca desde la API.
      this.empresas = await this.databaseService.getEmpresas();
      this.filtrar();
      if (await this.networkService.getCurrentStatus()) {
        const response = await this.apiService.get<{ success: boolean; data: Empresa[] }>('/empresas?solo_activas=false');
        if (response.success) {
          this.empresas = response.data;
          await this.databaseService.transaction('rw', this.databaseService.empresas, async () => {
            this.databaseService.invalidarVersionesCatalogos();
            await this.databaseService.empresas.clear();
            await this.databaseService.empresas.bulkPut(response.data);
          });
          this.filtrar();
        }
      }
    } catch (error: any) {
      console.error('Error al cargar empresas:', error);
      await this.showToast('Error al cargar empresas: ' + error.message, 'danger');
    } finally {
      this.loading = false;
    }
  }

  filtrar() {
    this.empresasFiltradas = filtrarCatalogo(
      this.empresas,
      this.searchTerm,
      (e) => [e.name, e.razon_social, e.ruc],
      this.estadoFilter,
      this.activa,
    );
  }

  nuevaEmpresa() {
    this.router.navigate(['/empresas/form']);
  }

  abrir(empresa: Empresa) {
    this.router.navigate(['/empresas/form', empresa.id]);
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }

  private async showToast(message: string, color: string = 'dark') {
    const toast = await this.toastController.create({ message, duration: 3000, position: 'bottom', color });
    await toast.present();
  }
}

import { Component } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { addIcons } from 'ionicons';
import { add } from 'ionicons/icons';
import { DatabaseService } from '../../services/database.service';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { NetworkService } from '../../services/network.service';
import { Cargo, Empresa } from '../../models/catalogo.model';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../components/lista-catalogo/aviso-sin-conexion.component';
import { estaActivo, filtrarCatalogo, FiltroEstado } from '../../components/lista-catalogo/filtro-catalogo';

/** Lista de cargos (estándar de catálogos: la fila abre la ficha; eliminar está en la ficha). */
@Component({
  selector: 'app-cargos-lista',
  templateUrl: './cargos-lista.page.html',
  styleUrls: ['./cargos-lista.page.scss'],
  standalone: true,
  imports: [CommonModule, FormsModule, IonicModule, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class CargosListaPage {
  cargos: Cargo[] = [];
  cargosFiltrados: Cargo[] = [];
  private empresas: Empresa[] = [];
  searchTerm = '';
  estadoFilter: FiltroEstado = 'activo';
  loading = false;
  readonly activo = (c: Cargo) => estaActivo((c as any).estado ?? (c as any).activo);

  constructor(
    private router: Router,
    private databaseService: DatabaseService,
    private apiService: ApiService,
    private authService: AuthService,
    private networkService: NetworkService,
  ) {
    addIcons({ add });
  }

  async ionViewWillEnter() {
    await this.loadCargos();
  }

  async recargar(ev: any) {
    await this.loadCargos();
    ev?.target?.complete();
  }

  /** Copia local (la mantiene la sincronización); con conexión se muestra lo último del servidor. */
  async loadCargos() {
    this.loading = true;
    try {
      this.empresas = await this.databaseService.getEmpresas();
      this.cargos = await this.databaseService.cargos.toArray();
      this.ordenarYFiltrar();
      if (await this.networkService.getCurrentStatus()) {
        const data = await this.apiService.get<Cargo[]>('/cargos');
        if (Array.isArray(data)) {
          this.cargos = data;
          this.ordenarYFiltrar();
        }
      }
    } catch (error: any) {
      console.error('Error al cargar cargos:', error);
    } finally {
      this.loading = false;
    }
  }

  private ordenarYFiltrar() {
    this.cargos.sort((a, b) => (a.name || '').localeCompare(b.name || '', 'es'));
    this.filtrar();
  }

  filtrar() {
    this.cargosFiltrados = filtrarCatalogo(
      this.cargos,
      this.searchTerm,
      (c) => [c.name, this.nombreEmpresa(c)],
      this.estadoFilter,
      this.activo,
    );
  }

  nombreEmpresa(c: Cargo): string {
    const id = (c as any).empresa_id;
    return id ? (this.empresas.find((e) => e.id === id)?.name ?? '') : '';
  }

  nuevoCargo() {
    this.router.navigate(['/cargos/form']);
  }

  abrir(cargo: Cargo) {
    this.router.navigate(['/cargos/form', cargo.id]);
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }
}

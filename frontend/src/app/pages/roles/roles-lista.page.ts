import { Component, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { IonicModule } from '@ionic/angular';
import { Router } from '@angular/router';
import { Rol } from '../../models/usuario.model';
import { UsuarioService } from '../../services/usuario.service';
import { AuthService } from '../../services/auth.service';
import { addIcons } from 'ionicons';
import { add } from 'ionicons/icons';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { filtrarCatalogo } from '../../components/lista-catalogo/filtro-catalogo';

/** Lista de roles (estándar de catálogos: la fila abre la ficha; eliminar está en la ficha). Requiere conexión. */
@Component({
  selector: 'app-roles-lista',
  templateUrl: './roles-lista.page.html',
  styleUrls: ['./roles-lista.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [CommonModule, FormsModule, IonicModule, ListaVaciaComponent],
})
export class RolesListaPage {
  roles: Rol[] = [];
  rolesFiltrados: Rol[] = [];
  searchTerm = '';
  isLoading = false;
  error = '';

  constructor(
    private usuarioService: UsuarioService,
    private authService: AuthService,
    private router: Router,
  ) {
    addIcons({ add });
  }

  ionViewWillEnter() {
    this.loadRoles();
  }

  async recargar(ev: any) {
    await this.loadRoles();
    ev?.target?.complete();
  }

  async loadRoles() {
    this.isLoading = true;
    this.error = '';
    try {
      const response: any = await this.usuarioService.getRoles();
      this.roles = response.data || response;
      this.filtrar();
    } catch (error) {
      console.error('Error cargando roles:', error);
      this.error = 'No se pudieron cargar los roles. Revisa tu conexión y desliza hacia abajo para reintentar.';
    } finally {
      this.isLoading = false;
    }
  }

  filtrar() {
    this.rolesFiltrados = filtrarCatalogo(this.roles, this.searchTerm, (r) => [r.name, r.description]);
  }

  nuevo() {
    this.router.navigate(['/roles/nuevo']);
  }

  abrir(rol: Rol) {
    this.router.navigate(['/roles/editar', rol.id]);
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }
}

import { Component, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { IonicModule } from '@ionic/angular';
import { Router } from '@angular/router';
import { Usuario } from '../../models/usuario.model';
import { UsuarioService } from '../../services/usuario.service';
import { AuthService } from '../../services/auth.service';
import { cumpleFiltroCorreo, esCorporativo, FiltroCorreo } from '../../services/correo-persona.service';
import { addIcons } from 'ionicons';
import { add, closeCircle } from 'ionicons/icons';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { filtrarCatalogo, FiltroEstado } from '../../components/lista-catalogo/filtro-catalogo';

/** Lista de usuarios (estándar de catálogos: la fila abre la ficha; eliminar está en la ficha). Requiere conexión. */
@Component({
  selector: 'app-usuarios-lista',
  templateUrl: './usuarios-lista.page.html',
  styleUrls: ['./usuarios-lista.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [CommonModule, FormsModule, IonicModule, ListaVaciaComponent],
})
export class UsuariosListaPage {
  usuarios: Usuario[] = [];
  usuariosFiltrados: Usuario[] = [];
  searchTerm = '';
  estadoFilter: FiltroEstado = 'activo';
  correoFilter: FiltroCorreo = 'todos';
  /** pendiente: aún entra con la contraseña temporal (o nunca recibió una). */
  claveFilter: 'todos' | 'pendiente' = 'todos';
  readonly esCorporativo = esCorporativo;
  isLoading = false;
  error = '';

  constructor(
    private usuarioService: UsuarioService,
    private authService: AuthService,
    private router: Router,
  ) {
    addIcons({ add, closeCircle });
  }

  ionViewWillEnter() {
    this.loadUsuarios();
  }

  async recargar(ev: any) {
    await this.loadUsuarios();
    ev?.target?.complete();
  }

  async loadUsuarios() {
    this.isLoading = true;
    this.error = '';
    try {
      const response: any = await this.usuarioService.getUsuarios();
      this.usuarios = response.data || response;
      this.filtrar();
    } catch (error) {
      console.error('Error cargando usuarios:', error);
      this.error = 'No se pudieron cargar los usuarios. Revisa tu conexión y desliza hacia abajo para reintentar.';
    } finally {
      this.isLoading = false;
    }
  }

  filtrar() {
    const candidatos = this.usuarios.filter((u: any) => {
      if (!cumpleFiltroCorreo(u.email, this.correoFilter)) return false;
      return this.claveFilter !== 'pendiente' || (!!u.debe_cambiar_clave && !esCorporativo(u.email));
    });
    this.usuariosFiltrados = filtrarCatalogo(
      candidatos,
      this.searchTerm,
      (u: any) => [u.name, u.email, u.personal?.dni],
      this.estadoFilter,
      (u) => !!u.activo,
    );
  }

  get hayFiltros(): boolean {
    return this.estadoFilter !== 'activo' || this.correoFilter !== 'todos' || this.claveFilter !== 'todos';
  }

  limpiarFiltros() {
    this.estadoFilter = 'activo';
    this.correoFilter = 'todos';
    this.claveFilter = 'todos';
    this.filtrar();
  }

  /** Roles en texto («Operador, Personal»): son información, no una excepción. */
  roles(u: Usuario): string {
    return (u.roles ?? []).map((r) => r.name).join(', ');
  }

  nuevo() {
    this.router.navigate(['/usuarios/nuevo']);
  }

  abrir(usuario: Usuario) {
    this.router.navigate(['/usuarios/editar', usuario.id]);
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }
}

import { Component, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { IonicModule } from '@ionic/angular';
import { AlertController } from '@ionic/angular/standalone';
import { Router } from '@angular/router';
import { Usuario } from '../../models/usuario.model';
import { UsuarioService } from '../../services/usuario.service';
import { AuthService } from '../../services/auth.service';
import { cumpleFiltroCorreo, esCorporativo, FiltroCorreo } from '../../services/correo-persona.service';

import { addIcons } from 'ionicons';
import {
  add,
  createOutline,
  trashOutline,
  arrowBackOutline,
  searchOutline,
} from 'ionicons/icons';
import { normalizarBusqueda } from '../../services/directorio.service';

@Component({
  selector: 'app-usuarios-lista',
  templateUrl: './usuarios-lista.page.html',
  styleUrls: ['./usuarios-lista.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [CommonModule, FormsModule, IonicModule],
})
export class UsuariosListaPage implements OnInit {
  usuarios: Usuario[] = [];
  usuariosFiltrados: Usuario[] = [];
  searchTerm: string = '';
  estadoFilter: 'activo' | 'inactivo' | 'todos' = 'todos';
  correoFilter: FiltroCorreo = 'todos';
  readonly esCorporativo = esCorporativo;
  isLoading: boolean = false;

  constructor(
    private usuarioService: UsuarioService,
    private authService: AuthService,
    private router: Router,
    private alertController: AlertController,
  ) {
    addIcons({
      add,
      createOutline,
      trashOutline,
      arrowBackOutline,
      searchOutline,
    });
  }

  ngOnInit() {
    this.loadUsuarios();
  }

  ionViewWillEnter() {
    this.loadUsuarios();
  }

  async loadUsuarios() {
    this.isLoading = true;
    try {
      const response: any = await this.usuarioService.getUsuarios();
      this.usuarios = response.data || response;
      this.filterUsuarios();
      this.isLoading = false;
    } catch (error) {
      console.error('Error cargando usuarios:', error);
      this.isLoading = false;
    }
  }

  filterUsuarios() {
    const term = normalizarBusqueda(this.searchTerm);
    this.usuariosFiltrados = this.usuarios.filter((usuario) => {
      if (this.estadoFilter === 'activo' && !usuario.activo) return false;
      if (this.estadoFilter === 'inactivo' && usuario.activo) return false;
      if (!cumpleFiltroCorreo(usuario.email, this.correoFilter)) return false;
      if (!term) return true;
      const ficha: any = (usuario as any).personal;
      return [usuario.name, usuario.email, ficha?.dni].some((c) => normalizarBusqueda(c).includes(term));
    });
  }

  nuevo() {
    if (!this.authService.hasPermission('users.create')) {
      this.showAlert('No tienes permisos para crear usuarios');
      return;
    }
    this.router.navigate(['/usuarios/nuevo']);
  }

  editar(id: number) {
    if (!this.authService.hasPermission('users.update')) {
      this.showAlert('No tienes permisos para editar usuarios');
      return;
    }
    this.router.navigate([`/usuarios/editar/${id}`]);
  }

  async eliminar(usuario: Usuario) {
    if (!this.authService.hasPermission('users.delete')) {
      this.showAlert('No tienes permisos para eliminar usuarios');
      return;
    }

    const alert = await this.alertController.create({
      header: 'Confirmar eliminación',
      message: `¿Estás seguro de eliminar al usuario ${usuario.name}?`,
      buttons: [
        {
          text: 'Cancelar',
          role: 'cancel',
        },
        {
          text: 'Eliminar',
          role: 'destructive',
          handler: () => {
            this.confirmarEliminacion(usuario.id!);
          },
        },
      ],
    });

    await alert.present();
  }

  async confirmarEliminacion(id: number) {
    try {
      await this.usuarioService.deleteUsuario(id);
      this.showAlert('Usuario eliminado correctamente');
      this.loadUsuarios();
    } catch (error) {
      console.error('Error eliminando usuario:', error);
      this.showAlert('Error al eliminar usuario');
    }
  }

  async showAlert(message: string) {
    const alert = await this.alertController.create({
      header: 'Información',
      message: message,
      buttons: ['OK'],
    });
    await alert.present();
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }
}

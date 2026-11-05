import { Component, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs/operators';
import { AlertController } from '@ionic/angular/standalone';
import { AuthService } from '../../services/auth.service';
import { DatabaseService } from '../../services/database.service';
import { addIcons } from 'ionicons';
import {
  homeOutline,
  addCircleOutline,
  listOutline,
  menuOutline,
  ellipsisVerticalOutline,
  documentTextOutline,
  clipboardOutline,
  settingsOutline,
  flaskOutline,
  businessOutline,
  briefcaseOutline,
  layersOutline,
  peopleOutline,
  shieldOutline,
  keyOutline,
  logOutOutline,
  personCircleOutline,
  closeOutline,
  trashOutline,
} from 'ionicons/icons';
import {
  IonIcon,
  IonTabBar,
  IonTabButton,
  IonTabs,
} from '@ionic/angular/standalone';

@Component({
  selector: 'app-tabs',
  templateUrl: 'tabs.page.html',
  styleUrls: ['tabs.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [CommonModule, IonIcon, IonTabBar, IonTabButton, IonTabs],
})
export class TabsPage {
  isMenuOpen = false;
  userName = '';
  currentUrl = '';

  constructor(
    private router: Router,
    private authService: AuthService,
    private alertController: AlertController,
    private databaseService: DatabaseService,
  ) {
    addIcons({
      homeOutline,
      addCircleOutline,
      listOutline,
      menuOutline,
      ellipsisVerticalOutline,
      documentTextOutline,
      clipboardOutline,
      settingsOutline,
      flaskOutline,
      businessOutline,
      briefcaseOutline,
      layersOutline,
      peopleOutline,
      shieldOutline,
      keyOutline,
      logOutOutline,
      personCircleOutline,
      closeOutline,
      trashOutline,
    });
    this.loadUserInfo();

    this.currentUrl = this.router.url;
    this.router.events
      .pipe(
        filter((event) => event instanceof NavigationEnd),
        takeUntilDestroyed(),
      )
      .subscribe(() => (this.currentUrl = this.router.url));
  }

  loadUserInfo() {
    const currentUser = this.authService.currentUserValue;
    if (currentUser) {
      this.userName = currentUser.name || 'Usuario';
    }
  }

  toggleMenu() {
    this.isMenuOpen = !this.isMenuOpen;
  }

  closeMenu() {
    this.isMenuOpen = false;
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }

  hasAnyPermission(permissions: string[]): boolean {
    return permissions.some((permission) => this.hasPermission(permission));
  }

  isActive(route: string): boolean {
    const path = this.currentUrl.split(/[?#]/)[0];

    // Editar (/inspecciones/form/:id) no pertenece a "Nueva" ni a "Inspecciones".
    if (route === '/inspecciones' || route === '/inspecciones/form') {
      return path === route;
    }

    return path === route || path.startsWith(`${route}/`);
  }

  isTabActive(route: string): boolean {
    return !this.isMenuOpen && this.isActive(route);
  }

  navigateTo(route: string) {
    this.closeMenu();
    this.router.navigate([route]);
  }

  async logout() {
    const alert = await this.alertController.create({
      header: 'Confirmar cierre de sesión',
      message: '¿Estás seguro de que deseas cerrar sesión?',
      buttons: [
        { text: 'Cancelar', role: 'cancel' },
        {
          text: 'Cerrar Sesión',
          role: 'destructive',
          handler: () => {
            this.closeMenu();
            this.authService.logout();
            this.router.navigate(['/login']);
          },
        },
      ],
    });
    await alert.present();
  }
  
  async logoutAndClearDB() {
    const alert = await this.alertController.create({
      header: 'Cerrar sesión y limpiar datos',
      message:
        'Se eliminará toda la base de datos local (IndexedDB). ' +
        'Los datos no sincronizados se perderán. ' +
        '¿Deseas continuar?',
      buttons: [
        {
          text: 'Cancelar',
          role: 'cancel',
        },
        {
          text: 'Sí, limpiar y cerrar sesión',
          role: 'destructive',
          handler: async () => {
            this.closeMenu();
            // Limpiar sesión localmente (sin llamada HTTP ni navegación)
            this.authService.clearSession();
            // Cerrar conexión Dexie activa, eliminar BD y recargar
            // Tras recargar, el auth guard redirige a /login
            await this.databaseService.closeAndResetDatabase();
          },
        },
      ],
    });

    await alert.present();
  }
}

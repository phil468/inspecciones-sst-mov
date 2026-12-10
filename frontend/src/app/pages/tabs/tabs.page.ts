import { AfterViewInit, Component, CUSTOM_ELEMENTS_SCHEMA, ElementRef, OnDestroy, ViewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs/operators';
import { AlertController } from '@ionic/angular/standalone';
import { BotiquinAccesoService } from '../../services/botiquin-acceso.service';
import { AuthService } from '../../services/auth.service';
import { SelectorZonaComponent } from '../../components/selector-zona/selector-zona.component';
import { addIcons } from 'ionicons';
import {
  homeOutline,
  addCircleOutline,
  add,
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
  createOutline,
  timeOutline,
  mailOutline,
  medkitOutline,
  bandageOutline,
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
  imports: [CommonModule, IonIcon, IonTabBar, IonTabButton, IonTabs, SelectorZonaComponent],
})
export class TabsPage implements AfterViewInit, OnDestroy {
  @ViewChild('panel') private panel?: ElementRef<HTMLElement>;
  @ViewChild('backdrop') private backdrop?: ElementRef<HTMLElement>;
  isMenuOpen = false;
  userName = '';
  currentUrl = '';

  constructor(
    private router: Router,
    private authService: AuthService,
    readonly accesoBotiquines: BotiquinAccesoService,
    private alertController: AlertController,
  ) {
    addIcons({
      medkitOutline,
      bandageOutline,
      homeOutline,
      addCircleOutline,
      add,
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
      createOutline,
      timeOutline,
      mailOutline,
    });
    this.loadUserInfo();
    void this.accesoBotiquines.refrescar();

    this.currentUrl = this.router.url;
    this.router.events
      .pipe(
        filter((event) => event instanceof NavigationEnd),
        takeUntilDestroyed(),
      )
      .subscribe(() => (this.currentUrl = this.router.url));
  }

  /**
   * El menú se cuelga de <body>: dentro de la página de Ionic (que usa «contain») Chrome a veces no
   * lo repintaba al abrirlo y solo aparecía al cambiar el tamaño de la ventana.
   */
  ngAfterViewInit() {
    for (const el of [this.backdrop, this.panel]) if (el) document.body.appendChild(el.nativeElement);
  }

  ngOnDestroy() {
    for (const el of [this.backdrop, this.panel]) el?.nativeElement.remove();
  }

  loadUserInfo() {
    const currentUser = this.authService.currentUserValue;
    if (currentUser) {
      this.userName = currentUser.name || 'Usuario';
    }
  }

  toggleMenu() {
    this.isMenuOpen = !this.isMenuOpen;
    // Pudieron habilitarlo (o quitarle el acceso) mientras tenía la app abierta.
    if (this.isMenuOpen) void this.accesoBotiquines.refrescar();
  }

  closeMenu() {
    this.isMenuOpen = false;
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }

  get esAdmin(): boolean {
    return this.authService.isAdmin();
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
          },
        },
      ],
    });
    await alert.present();
  }
  
}

import { Component, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { CommonModule } from '@angular/common';
import { Subscription } from 'rxjs';
import { AuthService } from '../services/auth.service';
import { SyncService } from '../services/sync.service';
import { SaludSistemaComponent } from '../components/salud-sistema/salud-sistema.component';
import { SelectorZonaComponent } from '../components/selector-zona/selector-zona.component';
import { Capacitor } from '@capacitor/core';
import { ActualizacionAppService, VersionAndroid } from '../services/actualizacion-app.service';
import { FirmaGuardadaService } from '../services/firma-guardada.service';
import { addIcons } from 'ionicons';
import {
  logOutOutline,
  personCircleOutline,
  syncOutline,
  addCircleOutline,
  listOutline,
  settingsOutline,
  clipboardOutline,
  documentsOutline,
  logoAndroid,
} from 'ionicons/icons';

@Component({
  selector: 'app-home',
  templateUrl: 'home.page.html',
  styleUrls: ['home.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, SaludSistemaComponent, SelectorZonaComponent],
})
export class HomePage {
  user: any = null;
  syncStatus = {
    total: 0,
    sincronizados: 0,
    pendientes: 0,
  };
  private syncSubscription?: Subscription;
  /** APK publicado, para el enlace de descarga (solo en la web). */
  apk: VersionAndroid | null = null;
  /** Es inspector y aún no registró su firma. */
  pedirFirma = false;
  urlApk = '';
  /** En el APK: versión más nueva publicada (tarjeta «Actualizar», aunque se haya pospuesto el aviso). */
  nuevaVersion: VersionAndroid | null = null;

  constructor(
    public router: Router,
    private authService: AuthService,
    private syncService: SyncService,
    private actualizacion: ActualizacionAppService,
    private firmaGuardada: FirmaGuardadaService,
  ) {
    addIcons({
      logOutOutline,
      personCircleOutline,
      syncOutline,
      addCircleOutline,
      listOutline,
      settingsOutline,
      clipboardOutline,
      documentsOutline,
      logoAndroid,
    });
  }

  actualizarApp() {
    if (this.nuevaVersion) this.actualizacion.descargar(this.nuevaVersion);
  }

  ionViewWillEnter() {
    this.loadUserData();
    // Al personal inspector se le pide registrar su firma (el resto firma en la inspección).
    void this.firmaGuardada.obtener().then((f) => (this.pedirFirma = !!f?.es_inspector && !f?.tiene));
    if (Capacitor.isNativePlatform()) {
      void this.actualizacion.nuevaDisponible().then((v) => (this.nuevaVersion = v));
    } else if (!this.apk) {
      void this.actualizacion.publicada().then((v) => {
        this.apk = v;
        this.urlApk = v ? this.actualizacion.urlCompleta(v) : '';
      });
    }

    // Emite el estado actual al suscribirse y de nuevo al terminar cada
    // sincronización, también las automáticas al recuperar la conexión.
    this.syncSubscription = this.syncService.syncStatus$.subscribe((status) => {
      if (!status.syncing) {
        this.loadSyncStatus();
      }
    });
  }

  ionViewWillLeave() {
    this.syncSubscription?.unsubscribe();
    this.syncSubscription = undefined;
  }

  loadUserData() {
    this.authService.currentUser$.subscribe((user) => {
      this.user = user;
    });
  }

  async loadSyncStatus() {
    try {
      const status = await this.syncService.getLocalStatus();
      this.syncStatus = status;
    } catch (error) {
      console.error('Error al cargar estado de sincronización:', error);
    }
  }

  goToRegistroForm() {
    this.router.navigate(['/registro-form']);
  }

  goToHistorial() {
    this.router.navigate(['/registro-lista']);
  }

  goToMantenimiento() {
    this.router.navigate(['/mantenimiento']);
  }

  goToInspeccionForm() {
    this.router.navigate(['/inspecciones/form']);
  }

  goToInspeccionLista() {
    this.router.navigate(['/inspecciones']);
  }

  goToMisInspecciones() {
    this.router.navigate(['/mis-inspecciones']);
  }

  async logout() {
    await this.authService.logout();
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }

  hasAnyMantenimientoPermission(): boolean {
    const permissions = [
      'campanias.view',
      'materiales.view',
      'fundos.view',
      'lotes.view',
      'motivos.view',
      'users.view',
      'roles.view',
    ];
    return permissions.some((p) => this.hasPermission(p));
  }
}

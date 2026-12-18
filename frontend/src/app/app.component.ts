import { Component, OnInit, CUSTOM_ELEMENTS_SCHEMA, NgZone } from '@angular/core';
import { CommonModule } from '@angular/common';
import { IonicModule } from '@ionic/angular';
import { AlertController } from '@ionic/angular/standalone';
import { SyncService } from './services/sync.service';
import { AuthService } from './services/auth.service';
import { PushNotificationService } from './services/push-notification.service';
import { DatabaseService } from './services/database.service';
import { AvisosEnVivoService } from './services/avisos-en-vivo.service';
import { ActualizacionAppService } from './services/actualizacion-app.service';
import { FirmaGuardadaService } from './services/firma-guardada.service';
import { NetworkService } from './services/network.service';
import { EntornoService } from './services/entorno.service';
import { environment } from '../environments/environment';
import { Router } from '@angular/router';
import { App } from '@capacitor/app';
import { Browser } from '@capacitor/browser';
import { Capacitor } from '@capacitor/core';

/**
 * Enlace propio de la app: el servidor vuelve aquí al terminar el ingreso con Microsoft. La app de
 * pruebas tiene el suyo (environment.esquemaApp) para no abrir la de producción.
 */
const ENLACE_APP = ((environment as { esquemaApp?: string }).esquemaApp ?? 'pe.movitecnica.inspeccionessst') + '://';

@Component({
  selector: 'app-root',
  templateUrl: 'app.component.html',
  styleUrls: ['app.component.scss'],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [CommonModule, IonicModule],
})
export class AppComponent implements OnInit {
  constructor(
    private syncService: SyncService,
    private authService: AuthService,
    private pushNotificationService: PushNotificationService,
    private alertController: AlertController,
    private databaseService: DatabaseService,
    private avisosEnVivo: AvisosEnVivoService,
    private actualizacion: ActualizacionAppService,
    private firmaGuardada: FirmaGuardadaService,
    private network: NetworkService,
    private router: Router,
    private zone: NgZone,
    readonly entorno: EntornoService,
  ) {
    // Antes que nada: la cinta «Entorno de pruebas» debe verse desde el login.
    void this.entorno.cargar();
    this.escucharRegresoMicrosoft();
  }

  /**
   * En el APK, el ingreso con Microsoft se hace en una pestaña de Chrome y el servidor vuelve con
   * pe.movitecnica.inspeccionessst://auth/callback?session=… (o ://login?error=…): se cierra la
   * pestaña y se sigue en la página equivalente de la app.
   */
  private escucharRegresoMicrosoft(): void {
    if (!Capacitor.isNativePlatform()) return;
    void App.addListener('appUrlOpen', ({ url }) => {
      if (!url?.startsWith(ENLACE_APP)) return;
      const ruta = '/' + url.slice(ENLACE_APP.length).replace(/^\/+/, '');
      if (!ruta.startsWith('/auth/callback') && !ruta.startsWith('/login')) return;
      void Browser.close().catch(() => undefined);
      this.zone.run(() => void this.router.navigateByUrl(ruta, { replaceUrl: true }));
    });
  }

  async ngOnInit() {
    // Verificar que la base de datos esté accesible
    try {
      await this.databaseService.ensureOpen();
    } catch (error: any) {
      console.error('Error crítico con la base de datos:', error);
      // Si ensureOpen no pudo recuperar la BD (no hizo reload automático),
      // intentar resetear y recargar como último recurso
      try {
        await DatabaseService.resetDatabase();
      } catch (resetErr) {
        console.error('No se pudo resetear la BD:', resetErr);
      }
      return;
    }

    // Iniciar auto-sync cuando la app carga
    this.initializeAutoSync();

    // Escuchar conflictos de sincronización
    this.listenToSyncConflicts();

    // Inicializar push notifications
    this.initializePushNotifications();

    // Avisos en tiempo real: inspecciones nuevas o cambiadas y sesiones cerradas.
    this.avisosEnVivo.iniciar();

    // En el APK: avisa si hay una versión más nueva publicada en el servidor.
    void this.actualizacion.revisar();

    // Firmas aceptadas sin conexión: se suben al volver la señal.
    this.network.isOnline$.subscribe((enLinea) => {
      if (enLinea && this.authService.isAuthenticated) void this.firmaGuardada.subirPendientes();
    });
  }

  private async initializeAutoSync() {
    // Esperar a que el usuario esté autenticado
    if (this.authService.isAuthenticated) {
      console.log('🚀 Iniciando sincronización automática...');
      this.syncService.startAutoSync();
    } else {
      // Escuchar cuando el usuario se autentique
      this.authService.authState$.subscribe((isAuth) => {
        if (isAuth) {
          console.log('🚀 Usuario autenticado - Iniciando auto-sync');
          this.syncService.startAutoSync();
        } else {
          console.log('🛑 Usuario no autenticado - Deteniendo auto-sync');
          this.syncService.stopAutoSync();
        }
      });
    }
  }

  private async initializePushNotifications() {
    // Inicializar solo cuando el usuario esté autenticado
    this.authService.authState$.subscribe(async (isAuth) => {
      if (isAuth) {
        console.log('🔔 Inicializando push notifications...');
        await this.pushNotificationService.initialize();
      }
    });
  }

  private listenToSyncConflicts() {
    this.syncService.conflicts$.subscribe(async (conflicts) => {
      if (conflicts.length > 0) {
        const mensaje =
          conflicts.length === 1
            ? 'Otra persona cambió un registro en el que trabajabas.'
            : `Otra persona cambió ${conflicts.length} registros en los que trabajabas.`;

        const alert = await this.alertController.create({
          header: 'Cambios en conflicto',
          message: `${mensaje} Tus cambios siguen guardados en este dispositivo. Abre la lista de inspecciones y pulsa "Resolver" para elegir qué versión conservar.`,
          buttons: ['Entendido'],
        });

        await alert.present();
      }
    });
  }
}

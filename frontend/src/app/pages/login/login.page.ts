import { Component, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router, ActivatedRoute } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { IonicModule } from '@ionic/angular';
import { LoadingController, ToastController } from '@ionic/angular/standalone';
import { AuthService } from '../../services/auth.service';
import { SyncService } from '../../services/sync.service';
import { ActualizacionAppService } from '../../services/actualizacion-app.service';
import { Capacitor } from '@capacitor/core';
import { Browser } from '@capacitor/browser';
import { addIcons } from 'ionicons';
import {
  leafOutline,
  logoMicrosoft,
  informationCircleOutline,
  shieldCheckmarkSharp,
  mailOutline,
  lockClosedOutline,
  eyeOutline,
  eyeOffOutline,
  logoAndroid,
} from 'ionicons/icons';

@Component({
  selector: 'app-login',
  templateUrl: './login.page.html',
  styleUrls: ['./login.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule],
})
export class LoginPage implements OnInit {
  loading = false;
  showPassword = false;

  // Credenciales
  email = '';
  password = '';

  currentYear = new Date().getFullYear();
  /** Enlace a la app Android publicada (solo en la web y si hay un APK en el servidor). */
  urlApk = '';

  constructor(
    private authService: AuthService,
    private syncService: SyncService,
    private router: Router,
    private route: ActivatedRoute,
    private loadingController: LoadingController,
    private toastController: ToastController,
    private actualizacion: ActualizacionAppService,
  ) {
    addIcons({
      leafOutline,
      logoMicrosoft,
      informationCircleOutline,
      shieldCheckmarkSharp,
      mailOutline,
      lockClosedOutline,
      eyeOutline,
      eyeOffOutline,
      logoAndroid,
    });
  }

  async ngOnInit() {
    // Si ya está autenticado, redirigir a home
    const isAuthenticated = this.authService.isAuthenticated;
    if (isAuthenticated) {
      const returnUrl = this.route.snapshot.queryParams['returnUrl'] || '/home';
      this.router.navigateByUrl(returnUrl, { replaceUrl: true });
      return;
    }

    // En la web se ofrece la app Android para que alguien nuevo la descargue sin iniciar sesión.
    if (!Capacitor.isNativePlatform()) {
      void this.actualizacion.publicada().then((v) => (this.urlApk = v ? this.actualizacion.urlCompleta(v) : ''));
    }

    // Errores con los que vuelve el inicio de sesión con Microsoft.
    const error = this.route.snapshot.queryParams['error'];
    const mensajes: Record<string, string> = {
      usuario_inactivo: 'Tu usuario está desactivado. Contacta al administrador.',
      cuenta_no_autorizada: 'Tu cuenta de Microsoft no tiene acceso a esta aplicación. Contacta al administrador.',
      sin_personal: 'Tu correo no está registrado en el personal de la aplicación. Pide a un administrador que te registre.',
      error_autenticacion: 'No se pudo iniciar sesión con Microsoft. Inténtalo de nuevo.',
      sesion_cerrada: 'Tu sesión se cerró: cambiaron tu contraseña o tu acceso. Vuelve a iniciar sesión.',
    };
    if (error) {
      this.showToast(mensajes[error] ?? 'No se pudo iniciar sesión. Inténtalo de nuevo.', 'danger');
    }
  }

  async loginWithCredentials() {
    if (!this.email || !this.password) {
      this.showToast('Por favor complete todos los campos', 'warning');
      return;
    }

    const loading = await this.loadingController.create({
      message: 'Iniciando sesión...',
      spinner: 'crescent',
    });
    await loading.present();

    try {
      // Login con email/password (los correos corporativos entran con Microsoft)
      const respuesta: any = await this.authService.loginWithCredentials(this.email.trim(), this.password);
      if (respuesta?.data?.user?.debe_cambiar_clave) {
        await loading.dismiss();
        this.router.navigateByUrl('/cambiar-clave', { replaceUrl: true });
        return;
      }

      // Descargar datos iniciales
      loading.message = 'Descargando datos iniciales...';
      await this.syncService.downloadCatalogos();

      loading.message = 'Descargando inspecciones...';
      await this.syncService.downloadInspecciones({ completa: true });

      loading.message = 'Descargando registros...';
      await this.syncService.downloadRegistros();

      await loading.dismiss();
      this.showToast('Bienvenido', 'success');

      // Redirigir a la URL solicitada si existe
      const returnUrl = this.route.snapshot.queryParams['returnUrl'] || '/home';
      // navigateByUrl permite navegar a rutas con parámetros completos
      this.router.navigateByUrl(returnUrl, { replaceUrl: true });
    } catch (error: any) {
      await loading.dismiss();
      console.error('Error en login:', error);
      this.showToast(error.message || 'Error al iniciar sesión', 'danger');
    }
  }

  async loginWithMicrosoft() {
    try {
      this.loading = true;

      // Obtener URL de Microsoft
      const returnUrl = this.route.snapshot.queryParams['returnUrl'];
      const response = await this.authService.getMicrosoftLoginUrl(returnUrl);

      if (response.success && response.redirect_url) {
        if (Capacitor.isNativePlatform()) {
          // En el APK: pestaña de Chrome dentro de la app; al terminar, el servidor vuelve a la app
          // (ver AppComponent) y la pestaña se cierra. Si el usuario la cierra antes, se reactiva el botón.
          const fin = await Browser.addListener('browserFinished', () => {
            this.loading = false;
            void fin.remove();
          });
          await Browser.open({ url: response.redirect_url });
        } else {
          window.location.href = response.redirect_url;
        }
      } else {
        console.error('Error al obtener URL de login');
        this.showToast('Error al conectar con Microsoft', 'danger');
      }
    } catch (error) {
      console.error('Error en login:', error);
      this.showToast('Error al iniciar sesión', 'danger');
      this.loading = false;
    }
  }

  togglePasswordVisibility() {
    this.showPassword = !this.showPassword;
  }

  async showToast(message: string, color: string = 'dark') {
    const toast = await this.toastController.create({
      message,
      duration: 3000,
      position: 'top',
      color,
    });
    await toast.present();
  }
}

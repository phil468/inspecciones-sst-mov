import { Injectable } from '@angular/core';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { environment } from '../../environments/environment';
import { ApiService } from './api.service';
import { AuthService } from './auth.service';
import { SyncService } from './sync.service';

/**
 * Avisos en tiempo real del backend C# (SignalR, /hubs/avisos).
 *
 * El servidor solo avisa que algo cambió; la app pide los datos por las rutas normales:
 * - "inspecciones": otra persona o dispositivo cambió inspecciones → sincronización incremental.
 * - "sesion": cambiaron la contraseña, los roles o el estado del usuario → se consulta /auth/me;
 *   si la sesión ya no vale, el interceptor la cierra y lleva al login.
 *
 * Si el canal no está disponible (sin conexión o backend Laravel), la app sigue con la
 * sincronización periódica de siempre.
 */
@Injectable({ providedIn: 'root' })
export class AvisosEnVivoService {
  private conexion?: HubConnection;
  private esperaSync?: ReturnType<typeof setTimeout>;
  private sincronizando = false;
  private repetir = false;

  constructor(
    private authService: AuthService,
    private apiService: ApiService,
    private syncService: SyncService,
  ) {}

  /** Se llama una vez al iniciar la app: conecta y desconecta según la sesión. */
  iniciar(): void {
    if (!(environment as any).avisosEnVivo) return;

    this.authService.authState$.subscribe((autenticado) => {
      if (autenticado) this.conectar();
      else this.desconectar();
    });

    // Al volver a la pestaña o a la app, ponerse al día por si se perdió algún aviso.
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'visible' && this.authService.isAuthenticated) {
        this.programarSync();
      }
    });
  }

  private async conectar(): Promise<void> {
    if (this.conexion) return;

    const url = environment.apiUrl.replace(/\/api\/v1\/?$/, '') + '/hubs/avisos';
    const conexion = new HubConnectionBuilder()
      .withUrl(url, { accessTokenFactory: () => this.authService.getToken() ?? '' })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000, 60000])
      .configureLogging(LogLevel.Warning)
      .build();

    conexion.on('inspecciones', () => this.programarSync());
    conexion.on('sesion', () => this.revisarSesion());
    // Mientras estuvo desconectado pudo perderse algún aviso.
    conexion.onreconnected(() => {
      this.programarSync();
      this.revisarSesion();
    });

    this.conexion = conexion;
    try {
      await conexion.start();
    } catch (error) {
      // Sin canal: queda la sincronización periódica. Se reintenta en el próximo inicio de sesión.
      console.warn('Avisos en tiempo real no disponibles:', error);
      this.conexion = undefined;
    }
  }

  private async desconectar(): Promise<void> {
    const conexion = this.conexion;
    this.conexion = undefined;
    clearTimeout(this.esperaSync);
    if (conexion && conexion.state !== HubConnectionState.Disconnected) {
      await conexion.stop().catch(() => undefined);
    }
  }

  /** Agrupa varios avisos seguidos en una sola sincronización. */
  private programarSync(): void {
    clearTimeout(this.esperaSync);
    this.esperaSync = setTimeout(() => this.sincronizar(), 1500);
  }

  private async sincronizar(): Promise<void> {
    if (!this.authService.isAuthenticated) return;
    if (this.sincronizando) {
      this.repetir = true;
      return;
    }
    this.sincronizando = true;
    try {
      await this.syncService.syncAll();
    } finally {
      this.sincronizando = false;
      if (this.repetir) {
        this.repetir = false;
        this.programarSync();
      }
    }
  }

  /** Un 401 lo maneja el interceptor (cierra la sesión); si sigue vigente, se actualizan roles y permisos. */
  private async revisarSesion(): Promise<void> {
    if (!this.authService.isAuthenticated) return;
    try {
      const respuesta: any = await this.apiService.get('/auth/me');
      if (respuesta?.data) this.authService.actualizarUsuario(respuesta.data);
    } catch {
      // Sin conexión u otro error: no se cierra la sesión por eso.
    }
  }
}

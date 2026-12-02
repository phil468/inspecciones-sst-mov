import { Injectable } from '@angular/core';
import { Capacitor } from '@capacitor/core';
import { BehaviorSubject, Observable } from 'rxjs';
import { Router } from '@angular/router';
import { User, AuthResponse } from '../models';
import { ApiService } from './api.service';
import { FotoService } from './foto.service';
import { DirectorioService } from './directorio.service';
import { FirmaGuardadaService } from './firma-guardada.service';

@Injectable({
  providedIn: 'root',
})
export class AuthService {
  private currentUserSubject: BehaviorSubject<User | null>;
  public currentUser$: Observable<User | null>;

  private authStateSubject: BehaviorSubject<boolean>;
  public authState$: Observable<boolean>;

  private tokenKey = 'auth_token';
  private userKey = 'auth_user';
  private lastSync = 'last_sync';

  constructor(
    private apiService: ApiService,
    private router: Router,
    private fotoService: FotoService,
    private directorioService: DirectorioService,
    private firmaGuardada: FirmaGuardadaService,
  ) {
    const storedUser = localStorage.getItem(this.userKey);
    const user = storedUser ? JSON.parse(storedUser) : null;

    this.currentUserSubject = new BehaviorSubject<User | null>(user);
    this.currentUser$ = this.currentUserSubject.asObservable();

    this.authStateSubject = new BehaviorSubject<boolean>(
      !!user && !!this.getToken(),
    );
    this.authState$ = this.authStateSubject.asObservable();
  }

  /**
   * Obtener usuario actual
   */
  get currentUserValue(): User | null {
    return this.currentUserSubject.value;
  }

  /**
   * Verificar si el usuario está autenticado
   */
  get isAuthenticated(): boolean {
    return !!this.getToken() && !!this.currentUserValue;
  }

  /**
   * Obtener token de autenticación
   */
  getToken(): string | null {
    return localStorage.getItem(this.tokenKey);
  }

  /**
   * Obtener URL de login con Microsoft
   */
  async getMicrosoftLoginUrl(returnUrl?: string): Promise<any> {
    const parametros: string[] = [];
    if (returnUrl) parametros.push(`returnUrl=${encodeURIComponent(returnUrl)}`);
    // En el APK, Microsoft vuelve a la app (enlace propio) y no a la web.
    if (Capacitor.isNativePlatform()) parametros.push('app=android');
    return this.apiService.get('/auth/microsoft' + (parametros.length ? '?' + parametros.join('&') : ''));
  }

  /**
   * Login con email y password
   */
  async loginWithCredentials(
    email: string,
    password: string,
  ): Promise<AuthResponse> {
    try {
      const response = await this.apiService.post('/auth/login', {
        email,
        password,
      });

      if (response.success && response.data) {
        this.saveSession(response);
      }

      return response;
    } catch (error: any) {
      throw new Error(error.message || 'Error al iniciar sesión');
    }
  }

  /**
   * Login con Microsoft OAuth
   */
  loginWithMicrosoft(): void {
    this.apiService.loginWithMicrosoft();
  }

  /**
   * Guardar sesión después del callback de Microsoft
   */
  saveSession(authResponse: AuthResponse): void {
    localStorage.setItem(this.tokenKey, authResponse.data.token);
    localStorage.setItem(this.userKey, JSON.stringify(authResponse.data.user));
    this.currentUserSubject.next(authResponse.data.user);
    this.authStateSubject.next(true);
  }

  /** Reemplaza los datos del usuario (roles y permisos) sin tocar el token. */
  actualizarUsuario(user: User): void {
    localStorage.setItem(this.userKey, JSON.stringify(user));
    this.currentUserSubject.next(user);
  }

  /**
   * Obtener usuario actual (sincrónico)
   */
  async getCurrentUser(): Promise<User | null> {
    return this.currentUserValue;
  }

  /**
   * Cargar usuario actual desde el servidor
   */
  async loadCurrentUser(): Promise<void> {
    try {
      const response = await this.apiService.get('/auth/me');
      if (response && response.data) {
        localStorage.setItem(this.userKey, JSON.stringify(response.data));
        this.currentUserSubject.next(response.data);
        this.authStateSubject.next(true);
      }
    } catch (error) {
      console.error('Error loading current user:', error);
      this.logout();
    }
  }

  /**
   * Logout
   */
  async logout(): Promise<void> {
    // La petición ya lleva el token: las cabeceras se arman al llamar a post. Así la sesión local
    // se borra al instante y el login no ve una sesión a medio cerrar (antes devolvía a /home
    // mientras el servidor respondía, y se veía la pantalla anterior antes del login).
    const revocar = this.apiService
      .post('/auth/logout', {})
      .catch((error) => console.error('Error during logout:', error));
    this.clearSession();
    await this.router.navigate(['/login'], { replaceUrl: true });
    await revocar;
  }

  /**
   * Limpiar sesión local
   */
  clearSession(): void {
    localStorage.removeItem(this.tokenKey);
    localStorage.removeItem(this.userKey);
    // localStorage.removeItem(this.lastSync);
    this.fotoService.limpiar();
    // La copia del directorio de personal (DNI, correos) no debe quedar en el dispositivo.
    void this.directorioService.limpiar();
    // Tampoco la copia cifrada de la firma guardada.
    void this.firmaGuardada.limpiar();
    this.currentUserSubject.next(null);
    this.authStateSubject.next(false);
  }

  /**
   * Verificar si el usuario tiene un permiso específico
   */
  hasPermission(permission: string): boolean {
    const user = this.currentUserValue;
    if (!user || !user.roles) {
      return false;
    }

    // Verificar en todos los roles del usuario
    return user.roles.some((role) =>
      role.permissions?.some((p) => p.name === permission),
    );
  }

  /**
   * Verificar si el usuario tiene un rol específico
   */
  hasRole(roleName: string): boolean {
    const user = this.currentUserValue;
    if (!user || !user.roles) {
      return false;
    }

    return user.roles.some((role) => role.name === roleName);
  }

  /**
   * Verificar si el usuario es administrador
   */
  isAdmin(): boolean {
    return this.hasRole('Administrador') || this.hasRole('admin');
  }

  /**
   * Verificar si el usuario es supervisor
   */
  isSupervisor(): boolean {
    return this.hasRole('Supervisor') || this.hasRole('supervisor');
  }

  /**
   * Verificar si el usuario es operador
   */
  isOperador(): boolean {
    return this.hasRole('Operador') || this.hasRole('operador');
  }
}

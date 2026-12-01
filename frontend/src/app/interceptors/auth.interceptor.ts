import { HttpInterceptorFn, HttpErrorResponse } from '@angular/common/http';
import { inject, Injector } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthService } from '../services/auth.service';
import { SyncService } from '../services/sync.service';

/** Una sola vez: varias peticiones pueden recibir el mismo 401 a la vez. */
let cerrandoPorInactivo = false;

/**
 * Usuario desactivado: antes de cerrar la sesión intenta subir lo que tenga pendiente en el teléfono
 * (el servidor acepta lo registrado antes de la desactivación).
 */
async function cerrarPorInactivo(injector: Injector): Promise<void> {
  if (cerrandoPorInactivo) return;
  cerrandoPorInactivo = true;
  try {
    await injector.get(SyncService).syncInspecciones();
  } catch {
    /* sin conexión o rechazado: se cierra igual */
  }
  injector.get(AuthService).clearSession();
  await injector.get(Router).navigate(['/login'], { queryParams: { error: 'usuario_inactivo' }, replaceUrl: true });
  cerrandoPorInactivo = false;
}

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const authService = inject(AuthService);
  const router = inject(Router);
  const injector = inject(Injector);

  // Excluir rutas de autenticación
  const excludedUrls = ['/auth/microsoft', '/auth/microsoft/callback'];
  const isExcluded = excludedUrls.some((url) => req.url.includes(url));

  // Agregar token si existe y no es ruta excluida
  const token = authService.getToken();
  if (token && !isExcluded) {
    req = req.clone({
      setHeaders: {
        Authorization: `Bearer ${token}`,
        Accept: 'application/json',
      },
    });
  }

  return next(req).pipe(
    catchError((error: HttpErrorResponse) => {
      // Si es 401 (no autorizado) y no es una ruta excluida
      const codigo = error.error?.error_code;
      if (error.status === 401 && codigo === 'debe_cambiar_clave') {
        // Contraseña temporal: hasta cambiarla solo puede usar esa pantalla.
        if (!router.url.startsWith('/cambiar-clave')) void router.navigate(['/cambiar-clave'], { replaceUrl: true });
        return throwError(() => error);
      }
      if (error.status === 401 && codigo === 'usuario_inactivo') {
        // Si la propia subida de pendientes responde así (ya pasó el plazo), no se repite.
        void cerrarPorInactivo(injector);
        return throwError(() => error);
      }
      if (error.status === 401 && !isExcluded) {
        // Solo hacer logout si el error es específicamente de autenticación
        // y no es un problema de permisos
        const errorMessage = error.error?.message || '';

        if (
          errorMessage.includes('Unauthenticated') ||
          errorMessage.includes('token') ||
          error.error?.error === 'Unauthenticated'
        ) {
          console.warn('Token inválido o expirado. Cerrando sesión...');
          // El token ya no sirve: pedir /auth/logout daría otro 401 en bucle.
          authService.clearSession();
          router.navigate(['/login'], {
            queryParams: { error: 'sesion_cerrada' },
            replaceUrl: true,
          });
        } else {
          // Si es un error de permisos, solo mostrar el error sin cerrar sesión
          console.error('Error 401:', errorMessage);
        }
      }

      return throwError(() => error);
    })
  );
};

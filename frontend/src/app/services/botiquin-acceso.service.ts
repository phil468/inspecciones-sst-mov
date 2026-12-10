import { Injectable } from '@angular/core';
import { ApiService } from './api.service';
import { AuthService } from './auth.service';

export interface AccesoBotiquines {
  activa: boolean;
  hasta: string | null;
  todos: boolean;
  puede_habilitar: boolean;
}

/**
 * Habilitación temporal del usuario para inspeccionar botiquines. No viene en los permisos del
 * rol: se consulta al servidor, que es quien decide en cada petición.
 */
@Injectable({ providedIn: 'root' })
export class BotiquinAccesoService {
  acceso: AccesoBotiquines | null = null;
  private usuario: number | null = null;

  constructor(private api: ApiService, private auth: AuthService) {
    this.auth.currentUser$.subscribe((u) => {
      const id = u?.id ?? null;
      if (id !== this.usuario) this.acceso = null;
      this.usuario = id;
    });
  }

  /** Habilitado por un administrador o supervisor (aparte de sus permisos). */
  get habilitado(): boolean {
    return !!this.acceso?.activa;
  }

  async refrescar(): Promise<void> {
    const id = this.usuario;
    if (id === null) return;
    try {
      const r = await this.api.get<any>('botiquin-habilitaciones/mias');
      if (id === this.usuario) this.acceso = r?.data ?? null;
    } catch {
      // Sin conexión se conserva lo último que se supo.
    }
  }
}

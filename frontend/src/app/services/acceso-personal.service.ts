import { Injectable } from '@angular/core';
import { AlertController, ToastController } from '@ionic/angular/standalone';
import { ApiService } from './api.service';
import { AuthService } from './auth.service';

/** Estado del acceso al sistema de una persona (GET /personal/accesos). */
export type EstadoAcceso = 'sin_correo' | 'microsoft' | 'sin_acceso' | 'pendiente' | 'con_acceso';

export interface AccesoPersonal {
  personal_id: number;
  estado: EstadoAcceso;
  usuario_id: number | null;
  email: string | null;
  roles: string[];
}

/** Hallazgos abiertos de una persona (la que tenía el correo antes, por lo general un cesado). */
export interface PendientesPersona {
  personal_id: number;
  name: string | null;
  hallazgos_abiertos: number;
  inspecciones: number;
}

export const ETIQUETA_ACCESO: Record<EstadoAcceso, string> = {
  sin_correo: 'Sin correo',
  microsoft: 'Entra con Microsoft',
  sin_acceso: 'Sin acceso',
  pendiente: 'Pendiente',
  con_acceso: 'Con acceso',
};

export const COLOR_ACCESO: Record<EstadoAcceso, string> = {
  sin_correo: 'medium',
  microsoft: 'tertiary',
  sin_acceso: 'danger',
  pendiente: 'warning',
  con_acceso: 'success',
};

/**
 * Acceso al sistema desde la pantalla de Personal: estado de cada persona, «Dar acceso y enviar
 * contraseña» (usuario nuevo con contraseña temporal) y «Reenviar contraseña temporal».
 * Los correos corporativos entran con Microsoft y no usan contraseña.
 */
@Injectable({ providedIn: 'root' })
export class AccesoPersonalService {
  constructor(
    private api: ApiService,
    private auth: AuthService,
    private alertController: AlertController,
    private toastController: ToastController,
  ) {}

  /** Administrador, quien gestiona personal o el supervisor. */
  puedeGestionar(): boolean {
    return this.auth.hasPermission('users.update') || this.auth.hasPermission('personal.update') || this.auth.isSupervisor();
  }

  puedeVerUsuarios(): boolean {
    return this.auth.hasPermission('users.view');
  }

  /** Estado de acceso por persona; sin ids, de todas. Devuelve un mapa vacío si falla (sin conexión). */
  async estados(ids?: number[]): Promise<Map<number, AccesoPersonal>> {
    const mapa = new Map<number, AccesoPersonal>();
    if (!navigator.onLine) return mapa;
    try {
      const filtro = ids?.length ? `?ids=${ids.join(',')}` : '';
      const r: any = await this.api.get(`/personal/accesos${filtro}`);
      for (const a of (r?.data ?? []) as AccesoPersonal[]) mapa.set(a.personal_id, a);
    } catch (e) {
      console.warn('No se pudo consultar el acceso del personal', e);
    }
    return mapa;
  }

  async estado(personalId: number): Promise<AccesoPersonal | null> {
    return (await this.estados([personalId])).get(personalId) ?? null;
  }

  /** Hay algo que enviar: usuario por crear o contraseña temporal sin cambiar. */
  puedeEnviar(a: AccesoPersonal | null | undefined): boolean {
    return !!a && (a.estado === 'sin_acceso' || a.estado === 'pendiente');
  }

  /** Crea su usuario (si falta) o reenvía la contraseña temporal, según su estado. true si se envió. */
  async enviarAcceso(a: AccesoPersonal, correo: string | null | undefined): Promise<boolean> {
    try {
      let mensaje: string;
      if (a.estado === 'sin_acceso') {
        if (!correo) throw new Error('La persona no tiene correo.');
        const r: any = await this.api.post(`/personal/${a.personal_id}/asegurar-acceso`, { correo_empresa: correo });
        mensaje = r?.message ?? 'Acceso enviado';
        await this.aviso(mensaje, 'success');
        // El correo era de alguien que dejó el puesto: se ofrece pasarle sus hallazgos abiertos.
        await this.ofrecerTraspaso(r?.data?.pendientes_anterior, a.personal_id, r?.data?.personal?.name);
        return true;
      } else {
        const r: any = await this.api.post(`/personal/${a.personal_id}/reenviar-acceso`, {});
        mensaje = r?.message ?? 'Contraseña temporal enviada';
      }
      await this.aviso(mensaje, 'success');
      return true;
    } catch (e: any) {
      const mensaje = e?.error?.message || e?.message || 'No se pudo enviar el acceso';
      const alerta = await this.alertController.create({ header: 'No se envió el acceso', message: mensaje, buttons: ['Aceptar'] });
      await alerta.present();
      await alerta.onDidDismiss();
      return false;
    }
  }

  /**
   * Tras guardar una ficha: si tiene un correo de otro dominio sin acceso o con la contraseña temporal
   * pendiente, pregunta si se le envía ahora. No envía nada sin confirmación.
   */
  async ofrecerEnvio(personalId: number, correo: string | null | undefined): Promise<void> {
    if (!this.puedeGestionar() || !correo) return;
    const a = await this.estado(personalId);
    if (!a || !this.puedeEnviar(a)) return;
    const alerta = await this.alertController.create({
      header: '¿Enviarle su acceso ahora?',
      message: a.estado === 'sin_acceso'
        ? `Se creará su usuario y se enviará una contraseña temporal a ${correo}.`
        : `Su usuario aún no tiene contraseña propia. Se enviará una contraseña temporal a ${a.email ?? correo}.`,
      buttons: [
        { text: 'Más tarde', role: 'cancel' },
        { text: 'Sí, enviar', role: 'confirm' },
      ],
    });
    await alerta.present();
    const { role } = await alerta.onDidDismiss();
    if (role === 'confirm') await this.enviarAcceso(a, correo);
  }

  /** Puede pasar los pendientes de una persona a otra. */
  puedeTraspasar(): boolean {
    return this.auth.hasPermission('personal.update');
  }

  async pendientes(personalId: number): Promise<PendientesPersona | null> {
    if (!navigator.onLine) return null;
    try {
      const r: any = await this.api.get(`/personal/${personalId}/pendientes`);
      return r?.data ?? null;
    } catch {
      return null;
    }
  }

  /** Pasa los hallazgos abiertos de una persona a otra. true si se hizo. */
  async traspasar(desdeId: number, haciaId: number): Promise<boolean> {
    try {
      const r: any = await this.api.post(`/personal/${desdeId}/traspasar-pendientes`, { a_personal_id: haciaId });
      await this.aviso(r?.message ?? 'Pendientes traspasados', 'success');
      return true;
    } catch (e: any) {
      const alerta = await this.alertController.create({
        header: 'No se traspasaron los pendientes',
        message: e?.error?.message || e?.message || 'Inténtalo de nuevo.',
        buttons: ['Aceptar'],
      });
      await alerta.present();
      await alerta.onDidDismiss();
      return false;
    }
  }

  /**
   * Tras un traspaso del correo: si quien lo tenía antes dejó hallazgos abiertos, pregunta si pasan a la
   * persona nueva. No hace nada sin confirmación.
   */
  async ofrecerTraspaso(p: PendientesPersona | null | undefined, haciaId: number, haciaNombre?: string | null): Promise<void> {
    if (!p || p.hallazgos_abiertos <= 0 || p.personal_id === haciaId || !this.puedeTraspasar()) return;
    const n = p.hallazgos_abiertos;
    const alerta = await this.alertController.create({
      header: '¿Pasarle los pendientes?',
      message: `${p.name ?? 'La persona anterior'} tiene ${n} hallazgo${n === 1 ? '' : 's'} abierto${n === 1 ? '' : 's'} como responsable `
        + `en ${p.inspecciones} inspecci${p.inspecciones === 1 ? 'ón' : 'ones'}. ¿Pasan a ${haciaNombre ?? 'esta persona'}? `
        + 'Lo ya cerrado sigue a nombre de quien lo hizo.',
      buttons: [
        { text: 'No', role: 'cancel' },
        { text: 'Sí, pasarlos', role: 'confirm' },
      ],
    });
    await alerta.present();
    const { role } = await alerta.onDidDismiss();
    if (role === 'confirm') await this.traspasar(p.personal_id, haciaId);
  }

  private async aviso(message: string, color: string) {
    const t = await this.toastController.create({ message, duration: 3500, position: 'bottom', color });
    await t.present();
  }
}

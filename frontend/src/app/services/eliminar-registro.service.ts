import { Injectable } from '@angular/core';
import { AlertController, LoadingController, ToastController } from '@ionic/angular/standalone';
import { NetworkService } from './network.service';

export interface EliminarOpciones {
  /** Qué se elimina, para el mensaje: «la sede "CHILCA"». */
  que: string;
  /** Llamada que elimina (API y copia local). */
  eliminar: () => Promise<unknown>;
  /** Mensaje al terminar: «Sede eliminada». */
  exito: string;
  /** Aviso extra en la confirmación (por ejemplo, sugerir inactivar). */
  detalle?: string;
}

/**
 * Eliminar desde la ficha de un catálogo: confirmación con el nombre del registro, requiere conexión,
 * muestra el motivo que devuelve el servidor si no se puede. Devuelve true si se eliminó.
 */
@Injectable({ providedIn: 'root' })
export class EliminarRegistroService {
  constructor(
    private alerts: AlertController,
    private loadings: LoadingController,
    private toasts: ToastController,
    private red: NetworkService,
  ) {}

  async confirmarYEliminar(o: EliminarOpciones): Promise<boolean> {
    if (!(await this.red.getCurrentStatus())) {
      await this.toast('Necesitas conexión para eliminar.', 'warning');
      return false;
    }

    const alerta = await this.alerts.create({
      header: 'Eliminar',
      message: `¿Eliminar ${o.que}? Esta acción no se puede deshacer.${o.detalle ? ' ' + o.detalle : ''}`,
      buttons: [
        { text: 'Cancelar', role: 'cancel' },
        { text: 'Eliminar', role: 'destructive' },
      ],
    });
    await alerta.present();
    if ((await alerta.onDidDismiss()).role !== 'destructive') return false;

    const cargando = await this.loadings.create({ message: 'Eliminando...' });
    await cargando.present();
    try {
      await o.eliminar();
      await this.toast(o.exito, 'success');
      return true;
    } catch (e: any) {
      console.error('Error al eliminar:', e);
      const motivo = e?.error?.message || e?.message;
      await this.toast(motivo ? `No se pudo eliminar: ${motivo}` : 'No se pudo eliminar.', 'danger');
      return false;
    } finally {
      await cargando.dismiss();
    }
  }

  private async toast(message: string, color: string): Promise<void> {
    const t = await this.toasts.create({ message, color, duration: 3000, position: 'bottom' });
    await t.present();
  }
}

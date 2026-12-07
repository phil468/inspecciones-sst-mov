import { Component, Input } from '@angular/core';
import { IonButton, IonIcon, NavController } from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { trashOutline } from 'ionicons/icons';
import { EliminarRegistroService } from '../../services/eliminar-registro.service';

/**
 * Botón «Eliminar» al final de la ficha de un catálogo (estándar: nunca desde la lista).
 * Confirma con el nombre del registro, elimina y vuelve a la lista.
 */
@Component({
  selector: 'app-boton-eliminar',
  standalone: true,
  imports: [IonButton, IonIcon],
  template: `
    <div class="zona-eliminar">
      <ion-button expand="block" fill="outline" color="danger" type="button" [disabled]="ocupado" (click)="eliminar()">
        <ion-icon slot="start" name="trash-outline"></ion-icon>
        {{ etiqueta }}
      </ion-button>
    </div>
  `,
})
export class BotonEliminarComponent {
  /** Texto del botón: «Eliminar sede». */
  @Input() etiqueta = 'Eliminar';
  /** Para la confirmación: «la sede "CHILCA"». */
  @Input() que = 'este registro';
  /** Mensaje al terminar: «Sede eliminada». */
  @Input() exito = 'Eliminado';
  /** Llamada que elimina (API y copia local). */
  @Input({ required: true }) accion!: () => Promise<unknown>;
  /** Ruta a la que vuelve al eliminar: la lista. */
  @Input({ required: true }) volverA!: string;
  /** Aviso extra en la confirmación. */
  @Input() detalle?: string;

  ocupado = false;

  constructor(
    private eliminarRegistro: EliminarRegistroService,
    private nav: NavController,
  ) {
    addIcons({ trashOutline });
  }

  async eliminar(): Promise<void> {
    this.ocupado = true;
    try {
      const ok = await this.eliminarRegistro.confirmarYEliminar({
        que: this.que,
        eliminar: this.accion,
        exito: this.exito,
        detalle: this.detalle,
      });
      if (ok) await this.nav.navigateBack(this.volverA);
    } finally {
      this.ocupado = false;
    }
  }
}

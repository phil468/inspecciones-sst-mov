import { Component, Input } from '@angular/core';
import { AsyncPipe, NgIf } from '@angular/common';
import { IonIcon } from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { cloudOfflineOutline } from 'ionicons/icons';
import { NetworkService } from '../../services/network.service';

/** Aviso de las listas: solo aparece sin conexión (con conexión no ocupa espacio). */
@Component({
  selector: 'app-aviso-sin-conexion',
  standalone: true,
  imports: [NgIf, AsyncPipe, IonIcon],
  template: `
    <div class="sin-conexion" *ngIf="(red.isOnline$ | async) === false" role="status">
      <ion-icon name="cloud-offline-outline" aria-hidden="true"></ion-icon>
      <span>{{ texto }}</span>
    </div>
  `,
  styles: [
    `
      .sin-conexion {
        display: flex;
        align-items: center;
        gap: 8px;
        padding: 10px 16px;
        font-size: 14px;
        background: var(--ion-color-warning-tint, #ffe9b3);
        color: var(--ion-color-warning-contrast, #1e2023);
      }
      ion-icon {
        font-size: 20px;
        flex: 0 0 auto;
      }
    `,
  ],
})
export class AvisoSinConexionComponent {
  /** Texto según lo que permite la lista sin conexión. */
  @Input() texto = 'Sin conexión: ves la última copia guardada; los cambios requieren conexión.';

  constructor(public red: NetworkService) {
    addIcons({ cloudOfflineOutline });
  }
}

import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { IonIcon } from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import {
  briefcaseOutline,
  businessOutline,
  calendarOutline,
  homeOutline,
  leafOutline,
  peopleOutline,
  personOutline,
  searchOutline,
  shieldCheckmarkOutline,
} from 'ionicons/icons';

/**
 * Estado vacío común de las listas de catálogos. El botón de acción (si lo hay) va como contenido:
 * <app-lista-vacia icono="..." titulo="..." texto="..."><ion-button>...</ion-button></app-lista-vacia>
 */
@Component({
  selector: 'app-lista-vacia',
  standalone: true,
  imports: [CommonModule, IonIcon],
  template: `
    <div class="lista-vacia">
      <ion-icon [name]="icono" aria-hidden="true"></ion-icon>
      <h2>{{ titulo }}</h2>
      <p *ngIf="texto">{{ texto }}</p>
      <ng-content></ng-content>
    </div>
  `,
  styles: [
    `
      .lista-vacia {
        display: flex;
        flex-direction: column;
        align-items: center;
        text-align: center;
        padding: 56px 24px;
        color: var(--ion-color-medium-shade, #5f6470);
      }
      ion-icon {
        font-size: 56px;
        color: var(--ion-color-medium-tint, #a0a5b0);
        margin-bottom: 12px;
      }
      h2 {
        margin: 0 0 6px;
        font-size: 18px;
        font-weight: 600;
        color: var(--ion-text-color, #1e2023);
      }
      p {
        margin: 0 0 16px;
        font-size: 14px;
      }
    `,
  ],
})
export class ListaVaciaComponent {
  @Input() icono = 'search-outline';
  @Input() titulo = 'Sin resultados';
  @Input() texto = '';

  constructor() {
    addIcons({
      briefcaseOutline,
      businessOutline,
      calendarOutline,
      homeOutline,
      leafOutline,
      peopleOutline,
      personOutline,
      searchOutline,
      shieldCheckmarkOutline,
    });
  }
}

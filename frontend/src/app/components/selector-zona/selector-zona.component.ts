import { Component, OnDestroy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { IonButton, IonItem, IonLabel, IonList, IonPopover } from '@ionic/angular/standalone';
import { alCambiarZona, cambiarZona, ZONAS_HORARIAS, ZonaHoraria, zonaActual } from '../../models/zona-horaria';

/**
 * Bandera con la zona horaria en uso (Perú, Colombia o Chile). Las fechas de las pantallas se
 * formatean al dibujarse, así que cambian solas al elegir otra zona.
 */
@Component({
  selector: 'app-selector-zona',
  standalone: true,
  imports: [CommonModule, IonButton, IonPopover, IonList, IonItem, IonLabel],
  template: `
    <ion-button [id]="idBoton" fill="clear" class="boton-zona" [attr.aria-label]="'Zona horaria: ' + zona.pais"
      [title]="'Zona horaria: ' + zona.pais">
      <ng-container *ngTemplateOutlet="bandera; context: { $implicit: zona.codigo }"></ng-container>
      <span class="codigo">{{ zona.codigo }}</span>
    </ion-button>
    <ion-popover [trigger]="idBoton" triggerAction="click" [dismissOnSelect]="true">
      <ng-template>
        <ion-list lines="none">
          <ion-item *ngFor="let z of zonas" button [detail]="false" (click)="elegir(z)" [class.activa]="z.id === zona.id">
            <span slot="start" class="bandera-item">
              <ng-container *ngTemplateOutlet="bandera; context: { $implicit: z.codigo }"></ng-container>
            </span>
            <ion-label>
              {{ z.pais }}
              <p>{{ desfase(z) }}</p>
            </ion-label>
          </ion-item>
        </ion-list>
      </ng-template>
    </ion-popover>

    <!-- Banderas simplificadas en SVG (los emoji de bandera no se ven en Windows). -->
    <ng-template #bandera let-codigo>
      <svg *ngIf="codigo === 'PE'" viewBox="0 0 3 2" class="bandera" aria-hidden="true">
        <rect width="3" height="2" fill="#D91023" /><rect x="1" width="1" height="2" fill="#fff" />
      </svg>
      <svg *ngIf="codigo === 'CO'" viewBox="0 0 3 2" class="bandera" aria-hidden="true">
        <rect width="3" height="2" fill="#CE1126" /><rect width="3" height="1.5" fill="#003893" />
        <rect width="3" height="1" fill="#FCD116" />
      </svg>
      <svg *ngIf="codigo === 'CL'" viewBox="0 0 3 2" class="bandera" aria-hidden="true">
        <rect width="3" height="2" fill="#D52B1E" /><rect width="3" height="1" fill="#fff" />
        <rect width="1" height="1" fill="#0039A6" />
        <polygon fill="#fff" points="0.5,0.2 0.57,0.42 0.8,0.42 0.61,0.55 0.68,0.78 0.5,0.64 0.32,0.78 0.39,0.55 0.2,0.42 0.43,0.42" />
      </svg>
    </ng-template>
  `,
  styles: [
    `
      .boton-zona { --padding-start: 6px; --padding-end: 6px; }
      .bandera { width: 24px; height: 16px; border-radius: 2px; box-shadow: 0 0 0 1px rgba(0, 0, 0, 0.25); display: block; }
      .codigo { margin-left: 6px; font-size: 12px; font-weight: 600; }
      .bandera-item { display: flex; margin-inline-end: 12px; }
      ion-item.activa { --background: rgba(var(--ion-color-primary-rgb), 0.12); }
    `,
  ],
})
export class SelectorZonaComponent implements OnDestroy {
  private static contador = 0;
  readonly idBoton = `selector-zona-${++SelectorZonaComponent.contador}`;
  readonly zonas = ZONAS_HORARIAS;
  zona: ZonaHoraria = zonaActual();
  private readonly dejar = alCambiarZona((z) => (this.zona = z));

  elegir(z: ZonaHoraria) {
    if (z.id === this.zona.id) return;
    cambiarZona(z.id);
  }

  /** "UTC-5" (o "UTC-3" en verano en Chile). */
  desfase(z: ZonaHoraria): string {
    const parte = new Intl.DateTimeFormat('en-US', { timeZone: z.id, timeZoneName: 'shortOffset' } as any)
      .formatToParts(new Date())
      .find((p) => p.type === 'timeZoneName')?.value;
    return parte?.replace('GMT', 'UTC') ?? '';
  }

  ngOnDestroy() {
    this.dejar();
  }
}

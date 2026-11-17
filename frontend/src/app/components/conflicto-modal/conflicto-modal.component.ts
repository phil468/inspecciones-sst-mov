import { Component, Input, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import {
  IonButton,
  IonButtons,
  IonContent,
  IonFooter,
  IonHeader,
  IonNote,
  IonSpinner,
  IonTitle,
  IonToolbar,
  ModalController,
} from '@ionic/angular/standalone';
import {
  ComparacionConflicto,
  ConflictoService,
  DiferenciaConflicto,
} from '../../services/conflicto.service';

/**
 * Muestra, campo por campo, qué tiene la inspección en este dispositivo y qué tiene en el
 * servidor. Se cierra con role "mia", "servidor" o "cancel" (decidir después).
 */
@Component({
  selector: 'app-conflicto-modal',
  standalone: true,
  imports: [
    CommonModule,
    IonHeader,
    IonToolbar,
    IonTitle,
    IonButtons,
    IonButton,
    IonContent,
    IonFooter,
    IonNote,
    IonSpinner,
  ],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-title>Conflicto en {{ comparacion?.numeroRegistro || numeroRegistro }}</ion-title>
        <ion-buttons slot="end">
          <ion-button (click)="cerrar('cancel')">Cerrar</ion-button>
        </ion-buttons>
      </ion-toolbar>
    </ion-header>

    <ion-content class="ion-padding">
      <p class="explicacion">
        Otra persona cambió esta inspección mientras trabajabas en ella.
        Revisa las diferencias y elige qué versión conservar.
      </p>
      <ion-note *ngIf="comparacion?.servidorActualizado">
        Última modificación en el servidor: {{ comparacion?.servidorActualizado }}
      </ion-note>

      <div *ngIf="cargando" class="estado"><ion-spinner name="crescent"></ion-spinner> Comparando versiones…</div>
      <p *ngIf="error" class="estado error">{{ error }}</p>

      <p *ngIf="comparacion && grupos.length === 0" class="estado">
        No se encontraron diferencias visibles (pueden ser solo de formato). Puedes usar cualquiera de las dos.
      </p>

      <section *ngFor="let grupo of grupos" class="grupo">
        <h3>{{ grupo.seccion }}</h3>
        <div class="fila encabezado">
          <span>Campo</span><span>En este dispositivo</span><span>En el servidor</span>
        </div>
        <div class="fila" *ngFor="let d of grupo.diferencias">
          <span class="campo">{{ d.campo }}</span>
          <span class="mio">{{ d.mio }}</span>
          <span class="servidor">{{ d.servidor }}</span>
        </div>
      </section>
    </ion-content>

    <ion-footer>
      <ion-toolbar>
        <div class="acciones">
          <ion-button fill="outline" color="medium" (click)="cerrar('cancel')">Decidir después</ion-button>
          <ion-button fill="outline" color="primary" (click)="cerrar('servidor')">
            Usar la del servidor
          </ion-button>
          <ion-button color="warning" (click)="cerrar('mia')">Conservar la mía</ion-button>
        </div>
        <p class="ayuda">
          <b>Usar la del servidor</b> descarta tus cambios en este dispositivo.
          <b>Conservar la mía</b> reemplaza en el servidor lo que hizo la otra persona.
        </p>
      </ion-toolbar>
    </ion-footer>
  `,
  styles: [
    `
      .explicacion { margin-top: 0; }
      .estado { display: flex; gap: 8px; align-items: center; margin: 16px 0; }
      .error { color: var(--ion-color-danger); }
      .grupo { margin-top: 20px; }
      .grupo h3 { font-size: 15px; margin: 0 0 6px; }
      .fila {
        display: grid;
        grid-template-columns: minmax(90px, 0.8fr) 1fr 1fr;
        gap: 8px;
        padding: 6px 0;
        border-bottom: 1px solid var(--ion-color-step-150, #ddd);
        font-size: 13px;
        word-break: break-word;
      }
      .encabezado { font-weight: 600; color: var(--ion-color-medium); font-size: 12px; }
      .campo { font-weight: 500; }
      .mio { color: var(--ion-color-warning-shade); }
      .servidor { color: var(--ion-color-primary); }
      .acciones { display: flex; flex-wrap: wrap; gap: 4px; justify-content: flex-end; padding: 4px 8px 0; }
      .ayuda { font-size: 12px; color: var(--ion-color-medium); margin: 4px 12px 8px; }
    `,
  ],
})
export class ConflictoModalComponent implements OnInit {
  @Input() localId!: string;
  @Input() numeroRegistro = '';

  comparacion?: ComparacionConflicto;
  grupos: { seccion: string; diferencias: DiferenciaConflicto[] }[] = [];
  cargando = true;
  error = '';

  constructor(
    private modalController: ModalController,
    private conflictoService: ConflictoService,
  ) {}

  async ngOnInit() {
    try {
      this.comparacion = await this.conflictoService.comparar(this.localId);
      const porSeccion = new Map<string, DiferenciaConflicto[]>();
      for (const d of this.comparacion.diferencias) {
        porSeccion.set(d.seccion, [...(porSeccion.get(d.seccion) ?? []), d]);
      }
      this.grupos = [...porSeccion].map(([seccion, diferencias]) => ({ seccion, diferencias }));
    } catch (e: any) {
      this.error = `No se pudo comparar: ${e?.message ?? 'error desconocido'}. Aún puedes elegir una opción.`;
    } finally {
      this.cargando = false;
    }
  }

  cerrar(rol: 'mia' | 'servidor' | 'cancel') {
    this.modalController.dismiss(null, rol);
  }
}

import { Component, EventEmitter, Input, OnChanges, Output, SimpleChanges } from '@angular/core';
import { CommonModule } from '@angular/common';
import { AlertController, IonButton, IonIcon, IonText, ToastController } from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { checkmarkCircleOutline, createOutline, saveOutline } from 'ionicons/icons';
import { FirmaGuardadaService } from '../../services/firma-guardada.service';

/**
 * Acciones bajo un recuadro de firma del formulario de inspección:
 * - «Usar firma guardada», si la persona ya guardó su firma.
 * - «Guardar firma para próximas veces», si acaba de firmar: pide que la persona acepte el
 *   consentimiento (Ley 29733) en ese momento y la guarda en el servidor.
 * La firma propia funciona sin conexión (copia cifrada del dispositivo); la de otras personas
 * necesita conexión.
 */
@Component({
  selector: 'app-firma-guardada',
  standalone: true,
  imports: [CommonModule, IonButton, IonIcon, IonText],
  template: `
    <div class="acciones-firma" *ngIf="personalId">
      <ion-button *ngIf="guardada && guardada !== firma" fill="outline" size="small" (click)="usar.emit(guardada)">
        <ion-icon slot="start" name="create-outline"></ion-icon>
        {{ propia ? 'Usar mi firma guardada' : 'Usar firma guardada' }}
      </ion-button>
      <ion-button *ngIf="firma && firma !== guardada && puedeGuardar" fill="clear" size="small" [disabled]="guardando"
        (click)="guardar()">
        <ion-icon slot="start" name="save-outline"></ion-icon>
        {{ guardando ? 'Guardando…' : 'Guardar firma para próximas veces' }}
      </ion-button>
      <ion-text *ngIf="firma && firma === guardada" color="success" class="nota">
        <ion-icon name="checkmark-circle-outline"></ion-icon> Firma guardada
      </ion-text>
    </div>
  `,
  styles: [
    `
      .acciones-firma { display: flex; flex-wrap: wrap; align-items: center; gap: 4px; margin-top: 4px; }
      .nota { display: inline-flex; align-items: center; gap: 4px; font-size: 13px; }
    `,
  ],
})
export class FirmaGuardadaComponent implements OnChanges {
  @Input() personalId?: number | null;
  /** Firma que está ahora en el recuadro. */
  @Input() firma?: string | null;
  @Input() nombre = '';
  /** Es la ficha de quien inició sesión. */
  @Input() propia = false;
  @Output() usar = new EventEmitter<string>();

  guardada: string | null = null;
  /** La guardó la persona desde su cuenta: nadie más la cambia. */
  private deLaPersona = false;
  guardando = false;

  constructor(
    private servicio: FirmaGuardadaService,
    private alert: AlertController,
    private toast: ToastController,
  ) {
    addIcons({ createOutline, saveOutline, checkmarkCircleOutline });
  }

  /** También sin conexión: el consentimiento queda en el teléfono y se sube al volver la señal. */
  get puedeGuardar(): boolean {
    return this.propia || !this.deLaPersona;
  }

  ngOnChanges(cambios: SimpleChanges): void {
    if (cambios['personalId'] || cambios['propia']) void this.cargar();
  }

  private async cargar(): Promise<void> {
    const id = this.personalId;
    this.guardada = null;
    this.deLaPersona = false;
    if (!id) return;
    if (this.propia) {
      const mia = await this.servicio.obtener();
      if (id === this.personalId) this.guardada = mia?.tiene && mia.firma ? mia.firma : null;
      return;
    }
    const f = await this.servicio.dePersona(id);
    if (id !== this.personalId) return; // cambió de persona mientras se consultaba
    this.guardada = f?.firma ?? null;
    this.deLaPersona = !!f?.guardada_por_la_persona;
  }

  async guardar(): Promise<void> {
    const id = this.personalId;
    const firma = this.firma;
    if (!id || !firma) return;
    const consentimiento = await this.servicio.consentimiento();
    if (!consentimiento) {
      await this.avisar('No se pudo obtener el texto del consentimiento. Revisa la conexión.', 'warning');
      return;
    }
    const quien = this.nombre || 'la persona';
    const a = await this.alert.create({
      header: this.propia ? 'Guardar tu firma' : `Guardar la firma de ${quien}`,
      subHeader: this.propia ? undefined : `Muéstrale este texto a ${quien}: solo se guarda si lo acepta.`,
      message: consentimiento.texto,
      cssClass: 'alerta-consentimiento',
      buttons: [
        { text: 'Cancelar', role: 'cancel' },
        { text: this.propia ? 'Acepto' : `${quien} acepta`, role: 'confirm' },
      ],
    });
    await a.present();
    const { role } = await a.onDidDismiss();
    if (role !== 'confirm') return;

    this.guardando = true;
    try {
      const r = this.propia
        ? await this.servicio.guardar(firma, consentimiento.version)
        : await this.servicio.guardarDePersona(id, firma, consentimiento.version);
      this.guardada = firma;
      await this.avisar(r === 'pendiente'
        ? 'Firma guardada en el teléfono: se registrará al volver la conexión.'
        : 'Firma guardada: la próxima vez podrás usarla con un toque.', 'success');
    } catch (e: any) {
      await this.avisar(e?.error?.message ?? 'No se pudo guardar la firma.', 'danger');
    } finally {
      this.guardando = false;
    }
  }

  private async avisar(message: string, color: string): Promise<void> {
    const t = await this.toast.create({ message, color, duration: 4000, position: 'bottom' });
    await t.present();
  }
}

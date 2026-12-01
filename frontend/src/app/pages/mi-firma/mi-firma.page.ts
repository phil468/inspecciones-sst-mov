import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  AlertController,
  IonBackButton,
  IonButton,
  IonButtons,
  IonCard,
  IonCardContent,
  IonCardHeader,
  IonCardTitle,
  IonCheckbox,
  IonContent,
  IonHeader,
  IonIcon,
  IonItem,
  IonNote,
  IonSpinner,
  IonTitle,
  IonToolbar,
  ToastController,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { saveOutline, trashOutline, shieldCheckmarkOutline, cloudUploadOutline } from 'ionicons/icons';
import { SignaturePadComponent } from '../../components/signature-pad/signature-pad.component';
import { FirmaGuardadaService, MiFirma } from '../../services/firma-guardada.service';
import { formatoFechaHora } from '../../models/zona-horaria';

/**
 * Cada persona guarda su firma para no dibujarla en cada inspección. Solo con su consentimiento
 * (Ley 29733); puede reemplazarla o borrarla cuando quiera.
 */
@Component({
  selector: 'app-mi-firma',
  standalone: true,
  imports: [
    CommonModule, FormsModule, IonHeader, IonToolbar, IonTitle, IonButtons, IonBackButton, IonContent,
    IonCard, IonCardHeader, IonCardTitle, IonCardContent, IonItem, IonCheckbox, IonButton,
    IonIcon, IonNote, IonSpinner, SignaturePadComponent,
  ],
  template: `
    <ion-header>
      <ion-toolbar color="primary">
        <ion-buttons slot="start"><ion-back-button defaultHref="/home"></ion-back-button></ion-buttons>
        <ion-title>Mi firma</ion-title>
      </ion-toolbar>
    </ion-header>

    <ion-content class="ion-padding">
      <div *ngIf="cargando" class="centro"><ion-spinner></ion-spinner></div>

      <ng-container *ngIf="!cargando && datos">
        <ion-card *ngIf="!datos.vinculado" color="warning">
          <ion-card-content>
            Tu usuario no está vinculado a una ficha de personal. Pide al administrador que la vincule para poder guardar tu firma.
          </ion-card-content>
        </ion-card>

        <ion-card *ngIf="datos.tiene && datos.firma">
          <ion-card-header>
            <ion-card-title>Tu firma guardada</ion-card-title>
          </ion-card-header>
          <ion-card-content>
            <img class="firma" [src]="datos.firma" alt="Tu firma guardada" />
            <ion-note>Guardada el {{ fecha(datos.consentimiento_at) }}. Al firmar una inspección, toca «Usar mi firma guardada».</ion-note>
            <ion-button expand="block" fill="outline" color="danger" (click)="borrar()" [disabled]="trabajando">
              <ion-icon slot="start" name="trash-outline"></ion-icon>
              Borrar mi firma
            </ion-button>
          </ion-card-content>
        </ion-card>

        <ion-card *ngIf="datos.vinculado">
          <ion-card-header>
            <ion-card-title>{{ datos.tiene ? 'Reemplazar mi firma' : 'Guardar mi firma' }}</ion-card-title>
          </ion-card-header>
          <ion-card-content>
            <p>Dibuja tu firma o sube una imagen (PNG o JPG):</p>
            <app-signature-pad [initialData]="subida" (signatureChange)="nueva = $event"></app-signature-pad>
            <ion-button fill="outline" size="small" (click)="archivo.click()" [disabled]="trabajando">
              <ion-icon slot="start" name="cloud-upload-outline"></ion-icon>
              Subir imagen de mi firma
            </ion-button>
            <input #archivo type="file" accept="image/png,image/jpeg,.png,.jpg,.jpeg" hidden (change)="subir($event)" />

            <div class="consentimiento">
              <ion-icon name="shield-checkmark-outline" color="primary"></ion-icon>
              <p>{{ datos.texto }}</p>
            </div>
            <ion-item lines="none">
              <ion-checkbox [(ngModel)]="acepto" labelPlacement="end" justify="start">
                Acepto que se guarde mi firma
              </ion-checkbox>
            </ion-item>
            <ion-button expand="block" (click)="guardar()" [disabled]="!nueva || !acepto || trabajando">
              <ion-icon slot="start" name="save-outline"></ion-icon>
              Guardar mi firma
            </ion-button>
          </ion-card-content>
        </ion-card>
      </ng-container>

      <ion-card *ngIf="!cargando && !datos" color="light">
        <ion-card-content>No se pudo consultar tu firma. Revisa tu conexión e inténtalo de nuevo.</ion-card-content>
      </ion-card>
    </ion-content>
  `,
  styles: [
    `
      .centro { display: flex; justify-content: center; padding: 32px; }
      .firma { display: block; max-width: 100%; max-height: 160px; margin: 0 auto 12px; background: #fff;
        border: 1px solid var(--ion-color-light-shade); border-radius: 8px; }
      .consentimiento { display: flex; gap: 10px; margin-top: 16px; font-size: 13px; color: var(--ion-color-medium-shade); }
      .consentimiento ion-icon { font-size: 22px; flex-shrink: 0; margin-top: 2px; }
      ion-note { display: block; margin-bottom: 12px; }
    `,
  ],
})
export class MiFirmaPage implements OnInit {
  datos: MiFirma | null = null;
  cargando = true;
  trabajando = false;
  nueva?: string;
  /** Imagen subida: se muestra en el recuadro y es la firma a guardar. */
  subida?: string;
  acepto = false;

  constructor(
    private firmas: FirmaGuardadaService,
    private toast: ToastController,
    private alert: AlertController,
  ) {
    addIcons({ saveOutline, trashOutline, shieldCheckmarkOutline, cloudUploadOutline });
  }

  async ngOnInit() {
    this.datos = await this.firmas.obtener();
    this.cargando = false;
  }

  /** PNG o JPG; si pesa más de 900 KB se reduce (el servidor acepta hasta 1 MB). */
  async subir(evento: Event): Promise<void> {
    const input = evento.target as HTMLInputElement;
    const archivo = input.files?.[0];
    input.value = '';
    if (!archivo) return;
    if (!['image/png', 'image/jpeg'].includes(archivo.type)) {
      await this.mostrar('La firma debe ser una imagen PNG o JPG', 'warning');
      return;
    }
    let dataUrl = await new Promise<string>((ok, mal) => {
      const lector = new FileReader();
      lector.onload = () => ok(String(lector.result));
      lector.onerror = () => mal(lector.error);
      lector.readAsDataURL(archivo);
    });
    if (archivo.size > 900 * 1024) dataUrl = await this.reducir(dataUrl);
    this.subida = dataUrl;
    this.nueva = dataUrl;
  }

  private reducir(dataUrl: string): Promise<string> {
    return new Promise((ok, mal) => {
      const img = new Image();
      img.onload = () => {
        const escala = Math.min(1, 900 / img.width, 450 / img.height);
        const canvas = document.createElement('canvas');
        canvas.width = Math.round(img.width * escala);
        canvas.height = Math.round(img.height * escala);
        const ctx = canvas.getContext('2d')!;
        ctx.fillStyle = '#fff';
        ctx.fillRect(0, 0, canvas.width, canvas.height);
        ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
        ok(canvas.toDataURL('image/jpeg', 0.85));
      };
      img.onerror = () => mal(new Error('Imagen no válida'));
      img.src = dataUrl;
    });
  }

  fecha(valor?: string | null) {
    return formatoFechaHora(valor, '');
  }

  async guardar() {
    if (!this.datos || !this.nueva || !this.acepto) return;
    this.trabajando = true;
    try {
      const r = await this.firmas.guardar(this.nueva, this.datos.version);
      this.datos = await this.firmas.obtener();
      this.nueva = undefined;
      this.subida = undefined;
      this.acepto = false;
      await this.mostrar(r === 'pendiente' ? 'Firma guardada en el teléfono: se registrará al volver la conexión.' : 'Firma guardada', 'success');
    } catch (e: any) {
      await this.mostrar(e?.error?.message || e?.message || 'No se pudo guardar la firma', 'danger');
    } finally {
      this.trabajando = false;
    }
  }

  async borrar() {
    const a = await this.alert.create({
      header: 'Borrar mi firma',
      message: 'Se borrará tu firma guardada. Las inspecciones que ya firmaste conservan su firma.',
      buttons: [{ text: 'Cancelar', role: 'cancel' }, { text: 'Borrar', role: 'confirm' }],
    });
    await a.present();
    if ((await a.onDidDismiss()).role !== 'confirm') return;
    this.trabajando = true;
    try {
      await this.firmas.borrar();
      this.datos = await this.firmas.obtener();
      await this.mostrar('Firma borrada', 'success');
    } catch (e: any) {
      await this.mostrar(e?.error?.message || 'No se pudo borrar la firma', 'danger');
    } finally {
      this.trabajando = false;
    }
  }

  private async mostrar(message: string, color: string) {
    const t = await this.toast.create({ message, color, duration: 2500, position: 'bottom' });
    await t.present();
  }
}

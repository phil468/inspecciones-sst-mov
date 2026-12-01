import { Component, Input, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import {
  AlertController,
  IonBadge,
  IonButton,
  IonButtons,
  IonContent,
  IonFooter,
  IonHeader,
  IonIcon,
  IonItem,
  IonLabel,
  IonList,
  IonSpinner,
  IonTitle,
  IonToolbar,
  ModalController,
  ToastController,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { closeOutline, refreshOutline, sendOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { formatoFechaHora } from '../../models/zona-horaria';

interface Aviso {
  id: number;
  destinatario?: string | null;
  correo?: string | null;
  cargo?: string | null;
  rol?: string | null;
  estado: string;
  motivo?: string | null;
  hallazgos?: number | null;
  enviado_por?: string | null;
  solicitado_at?: string | null;
  enviado_at?: string | null;
}

const ESTADOS: Record<string, { texto: string; color: string }> = {
  sent: { texto: 'Enviado', color: 'success' },
  queued: { texto: 'En cola', color: 'medium' },
  sending: { texto: 'Enviando', color: 'medium' },
  retrying: { texto: 'Reintentando', color: 'warning' },
  error: { texto: 'Error', color: 'danger' },
  omitted: { texto: 'No enviado', color: 'warning' },
};

/**
 * Campanita de la lista: historial de avisos por correo de la inspección (a quién, a qué correo,
 * su puesto y rol, cuándo y quién lo envió) y el botón para enviarlos. Lo ven quien creó la
 * inspección, sus inspectores y los administradores.
 */
@Component({
  selector: 'app-avisos-inspeccion',
  standalone: true,
  imports: [
    CommonModule, IonHeader, IonToolbar, IonTitle, IonButtons, IonButton, IonIcon, IonContent, IonList, IonItem,
    IonLabel, IonBadge, IonSpinner, IonFooter,
  ],
  template: `
    <ion-header>
      <ion-toolbar color="primary">
        <ion-title>Avisos enviados</ion-title>
        <ion-buttons slot="end">
          <ion-button (click)="cargar()" aria-label="Actualizar"><ion-icon slot="icon-only" name="refresh-outline"></ion-icon></ion-button>
          <ion-button (click)="cerrar()" aria-label="Cerrar"><ion-icon slot="icon-only" name="close-outline"></ion-icon></ion-button>
        </ion-buttons>
      </ion-toolbar>
    </ion-header>
    <ion-content>
      <div *ngIf="cargando" class="centro"><ion-spinner></ion-spinner></div>
      <p *ngIf="!cargando && error" class="ion-padding">{{ error }}</p>
      <p *ngIf="!cargando && !error && avisos.length === 0" class="ion-padding vacio">Aún no se enviaron avisos de esta inspección.</p>
      <ion-list *ngIf="!cargando && avisos.length > 0">
        <ion-item *ngFor="let a of avisos">
          <ion-label class="ion-text-wrap">
            <h3>{{ a.destinatario || 'Sin nombre' }}</h3>
            <p *ngIf="a.cargo || a.rol">{{ a.cargo }}<span *ngIf="a.cargo && a.rol"> · </span><span *ngIf="a.rol">{{ rol(a.rol) }}</span></p>
            <p>{{ a.correo || 'Sin correo' }}</p>
            <p>
              Pedido: {{ fecha(a.solicitado_at) }}<span *ngIf="a.enviado_at"> · Enviado: {{ fecha(a.enviado_at) }}</span>
              <span *ngIf="a.enviado_por"> · Por {{ a.enviado_por }}</span>
            </p>
            <p *ngIf="a.motivo && a.estado !== 'sent'" class="motivo">{{ a.motivo }}</p>
          </ion-label>
          <ion-badge slot="end" [color]="estado(a).color">{{ estado(a).texto }}</ion-badge>
        </ion-item>
      </ion-list>
    </ion-content>
    <ion-footer>
      <ion-toolbar>
        <ion-button expand="block" (click)="enviar()" [disabled]="enviando">
          <ion-icon slot="start" name="send-outline"></ion-icon>
          {{ enviando ? 'Enviando…' : 'Enviar avisos ahora' }}
        </ion-button>
      </ion-toolbar>
    </ion-footer>
  `,
  styles: [
    `
      .centro { display: flex; justify-content: center; padding: 32px; }
      .vacio { color: var(--ion-color-medium); text-align: center; }
      .motivo { color: var(--ion-color-warning-shade); }
      ion-footer ion-toolbar { padding: 0 12px; }
    `,
  ],
})
export class AvisosInspeccionComponent implements OnInit {
  @Input() localId!: string;
  avisos: Aviso[] = [];
  cargando = false;
  enviando = false;
  error = '';

  constructor(
    private api: ApiService,
    private modalCtrl: ModalController,
    private alert: AlertController,
    private toast: ToastController,
  ) {
    addIcons({ closeOutline, refreshOutline, sendOutline });
  }

  ngOnInit(): void {
    void this.cargar();
  }

  async cargar(): Promise<void> {
    this.cargando = true;
    this.error = '';
    try {
      const r: any = await this.api.get(`/inspecciones/${this.localId}/notificaciones`);
      this.avisos = r?.data ?? [];
    } catch (e: any) {
      this.error = e?.error?.message || 'No se pudo cargar el historial de avisos.';
    } finally {
      this.cargando = false;
    }
  }

  async enviar(): Promise<void> {
    const a = await this.alert.create({
      header: 'Enviar avisos',
      message: 'Se enviará un correo a cada responsable de los hallazgos de esta inspección.',
      buttons: [
        { text: 'Cancelar', role: 'cancel' },
        { text: 'Enviar', role: 'confirm' },
      ],
    });
    await a.present();
    if ((await a.onDidDismiss()).role !== 'confirm') return;
    this.enviando = true;
    try {
      const r: any = await this.api.post(`/inspecciones/${this.localId}/notificar`, {});
      await this.avisar(r?.message || 'Avisos enviados', 'success');
      await this.cargar();
      // La cola los envía en unos segundos: se vuelve a consultar para ver el estado final.
      setTimeout(() => void this.cargar(), 6000);
    } catch (e: any) {
      await this.avisar(e?.error?.message || e?.message || 'No se pudieron enviar los avisos', 'danger');
    } finally {
      this.enviando = false;
    }
  }

  estado(a: Aviso) {
    return ESTADOS[a.estado] ?? { texto: a.estado, color: 'medium' };
  }

  rol(r: string): string {
    return r
      .split(',')
      .map((x) => x.trim())
      .map((x) => (x === 'responsable' ? 'Responsable' : x === 'inspector' ? 'Inspector' : x))
      .join(', ');
  }

  fecha(v?: string | null): string {
    return formatoFechaHora(v, '—');
  }

  cerrar(): void {
    void this.modalCtrl.dismiss();
  }

  private async avisar(message: string, color: string): Promise<void> {
    const t = await this.toast.create({ message, color, duration: 3500, position: 'bottom' });
    await t.present();
  }
}

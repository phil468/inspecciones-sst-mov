import { Component, ElementRef, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  AlertController,
  IonBackButton,
  IonButton,
  IonButtons,
  IonCard,
  IonCardContent,
  IonCheckbox,
  IonContent,
  IonHeader,
  IonIcon,
  IonInput,
  IonItem,
  IonLabel,
  IonList,
  IonNote,
  IonTitle,
  IonToggle,
  IonToolbar,
  ToastController,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { addOutline, mailOutline, trashOutline, helpCircleOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { NetworkService } from '../../services/network.service';
import { RecorridoService } from '../../services/recorrido.service';
import { RECORRIDO_RESPONSABLES } from './recorrido';

interface Destinatario {
  id: number;
  email: string;
  nombre?: string | null;
  activo: boolean;
  reporte_sistema: boolean;
  avisos_botiquin: boolean;
}

/**
 * Responsables del sistema (solo administradores): correos que reciben el reporte diario de
 * sincronizaciones y los avisos de salud de la app. Necesita conexión.
 */
@Component({
  selector: 'app-responsables-sistema',
  standalone: true,
  imports: [
    CommonModule, FormsModule, IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonCard,
    IonCardContent, IonCheckbox, IonList, IonItem, IonLabel, IonInput, IonButton, IonIcon, IonToggle, IonNote,
  ],
  template: `
    <ion-header>
      <ion-toolbar color="primary">
        <ion-buttons slot="start"><ion-back-button defaultHref="/home"></ion-back-button></ion-buttons>
        <ion-title>Responsables del sistema</ion-title>
        <ion-buttons slot="end">
          <ion-button data-ayuda="ayuda" (click)="ayuda()" title="Cómo funciona" aria-label="Ver cómo funciona esta pantalla">
            <ion-icon slot="icon-only" name="help-circle-outline"></ion-icon>
          </ion-button>
        </ion-buttons>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      <p class="ayuda">
        Estos correos reciben cada mañana el <b>reporte diario</b> (sincronizaciones de sedes, áreas y cesados del .31
        y la salud de la app) y los <b>avisos</b> cuando algo falla. Si no hay ninguno activo, llegan a los administradores.
        Marca <b>Avisos de botiquines</b> en quien deba enterarse de los no conformes y los insumos por vencer.
      </p>

      <ion-card data-ayuda="agregar">
        <ion-card-content>
          <ion-item>
            <ion-input label="Correo" labelPlacement="stacked" type="email" placeholder="nombre@movitecnica.com.pe"
              [(ngModel)]="nuevoEmail"></ion-input>
          </ion-item>
          <ion-item>
            <ion-input label="Nombre o cargo (opcional)" labelPlacement="stacked" placeholder="Programador de sistemas"
              [(ngModel)]="nuevoNombre" [maxlength]="150"></ion-input>
          </ion-item>
          <ion-button expand="block" (click)="agregar()" [disabled]="guardando || !nuevoEmail.trim()">
            <ion-icon slot="start" name="add-outline"></ion-icon> Agregar
          </ion-button>
        </ion-card-content>
      </ion-card>

      <p *ngIf="cargando">Cargando…</p>
      <p *ngIf="error" class="error">{{ error }}</p>
      <ion-list *ngIf="!cargando && !error">
        <ion-item *ngFor="let d of lista">
          <ion-icon slot="start" name="mail-outline" [color]="d.activo ? 'primary' : 'medium'"></ion-icon>
          <ion-label class="ion-text-wrap">
            <h3>{{ d.email }}</h3>
            <p *ngIf="d.nombre">{{ d.nombre }}</p>
            <div class="recibe">
              <ion-checkbox data-ayuda="reporte" labelPlacement="end" [checked]="d.reporte_sistema"
                (ionChange)="cambiar(d, 'reporte_sistema', $any($event).detail.checked)">Reporte del sistema</ion-checkbox>
              <ion-checkbox data-ayuda="botiquines" labelPlacement="end" [checked]="d.avisos_botiquin"
                (ionChange)="cambiar(d, 'avisos_botiquin', $any($event).detail.checked)">Avisos de botiquines</ion-checkbox>
            </div>
          </ion-label>
          <ion-toggle data-ayuda="activo" slot="end" [checked]="d.activo" (ionChange)="cambiar(d, 'activo', $any($event).detail.checked)"
            [attr.aria-label]="'Recibe correos: ' + d.email"></ion-toggle>
          <ion-button slot="end" fill="clear" color="danger" (click)="quitar(d)" [attr.aria-label]="'Quitar ' + d.email">
            <ion-icon slot="icon-only" name="trash-outline"></ion-icon>
          </ion-button>
        </ion-item>
        <ion-item *ngIf="lista.length === 0" lines="none">
          <ion-note>No hay responsables: el reporte llega a los administradores.</ion-note>
        </ion-item>
      </ion-list>
    </ion-content>
  `,
  styles: [`.recibe { display: flex; flex-wrap: wrap; gap: 4px 16px; margin-top: 6px; font-size: 14px; } .ayuda { color: var(--ion-color-medium); font-size: 14px; } .error { color: var(--ion-color-danger); }`],
})
export class ResponsablesSistemaPage implements OnInit {
  lista: Destinatario[] = [];
  cargando = false;
  guardando = false;
  error = '';
  nuevoEmail = '';
  nuevoNombre = '';

  constructor(
    private api: ApiService,
    private network: NetworkService,
    private alert: AlertController,
    private toast: ToastController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ helpCircleOutline, addOutline, mailOutline, trashOutline });
  }

  ayuda() {
    this.recorrido.iniciar('responsables-sistema', this.host.nativeElement, RECORRIDO_RESPONSABLES);
  }

  ngOnInit(): void {
    void this.cargar();
  }

  async cargar(): Promise<void> {
    if (!this.network.isOnline) {
      this.error = 'Necesitas conexión para ver y cambiar los responsables del sistema.';
      return;
    }
    this.cargando = true;
    this.error = '';
    try {
      const r: any = await this.api.get('/destinatarios-sistema');
      this.lista = r?.data ?? [];
    } catch (e: any) {
      this.error = e?.error?.message ?? 'No se pudo cargar la lista.';
    } finally {
      this.cargando = false;
    }
  }

  async agregar(): Promise<void> {
    this.guardando = true;
    try {
      const r: any = await this.api.post('/destinatarios-sistema', { email: this.nuevoEmail.trim(), nombre: this.nuevoNombre.trim() });
      this.nuevoEmail = '';
      this.nuevoNombre = '';
      await this.avisar(r?.message ?? 'Correo agregado', 'success');
      await this.cargar();
    } catch (e: any) {
      await this.avisar(e?.error?.message ?? 'No se pudo agregar el correo.', 'danger');
    } finally {
      this.guardando = false;
    }
  }

  async cambiar(d: Destinatario, campo: 'activo' | 'reporte_sistema' | 'avisos_botiquin', valor: boolean): Promise<void> {
    if (d[campo] === valor) return;
    try {
      await this.api.put(`/destinatarios-sistema/${d.id}`, { [campo]: valor });
      d[campo] = valor;
    } catch (e: any) {
      await this.avisar(e?.error?.message ?? 'No se pudo actualizar.', 'danger');
      await this.cargar();
    }
  }

  async quitar(d: Destinatario): Promise<void> {
    const a = await this.alert.create({
      header: 'Quitar correo',
      message: `${d.email} dejará de recibir el reporte diario y los avisos.`,
      buttons: [{ text: 'Cancelar', role: 'cancel' }, { text: 'Quitar', role: 'destructive' }],
    });
    await a.present();
    if ((await a.onDidDismiss()).role !== 'destructive') return;
    try {
      await this.api.delete(`/destinatarios-sistema/${d.id}`);
      await this.cargar();
    } catch (e: any) {
      await this.avisar(e?.error?.message ?? 'No se pudo quitar.', 'danger');
    }
  }

  private async avisar(message: string, color: string): Promise<void> {
    const t = await this.toast.create({ message, color, duration: 3500, position: 'bottom' });
    await t.present();
  }
}

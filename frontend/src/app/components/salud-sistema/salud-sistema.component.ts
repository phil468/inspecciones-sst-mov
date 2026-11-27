import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { firstValueFrom, timeout } from 'rxjs';
import {
  IonCard,
  IonCardHeader,
  IonCardTitle,
  IonCardContent,
  IonItem,
  IonLabel,
  IonIcon,
  IonButton,
  IonNote,
  ToastController,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { alertCircle, warning, checkmarkCircle, mailOutline, refreshOutline, documentTextOutline } from 'ionicons/icons';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../services/auth.service';
import { NetworkService } from '../../services/network.service';

interface Chequeo {
  clave: string;
  nombre: string;
  estado: 'ok' | 'advertencia' | 'error' | 'sin_configurar';
  detalle: string;
  vence_el?: string | null;
  dias_restantes?: number | null;
}

/** Permisos con los que la API muestra la salud (administradores). */
const PERMISOS_SALUD = ['roles.update', 'users.update'];

/**
 * Panel "Salud del sistema" del Inicio, solo para administradores: secretos de Microsoft que vencen,
 * directorio y cola de correos. Si todo está bien queda en una línea; si no, muestra los problemas.
 */
@Component({
  selector: 'app-salud-sistema',
  standalone: true,
  imports: [CommonModule, IonCard, IonCardHeader, IonCardTitle, IonCardContent, IonItem, IonLabel, IonIcon, IonButton, IonNote],
  template: `
    <ion-card *ngIf="visible" class="salud" [class.con-problemas]="problemas.length > 0">
      <ion-card-header>
        <ion-card-title>
          <ion-icon [name]="icono(estadoGeneral)" [color]="color(estadoGeneral)"></ion-icon>
          Salud del sistema
        </ion-card-title>
      </ion-card-header>
      <ion-card-content>
        <p *ngIf="cargando">Revisando…</p>
        <p *ngIf="!cargando && error">{{ error }}</p>
        <p *ngIf="!cargando && !error && problemas.length === 0">Todo funciona bien.</p>

        <ion-item *ngFor="let c of (verTodo ? chequeos : problemas)" lines="none" class="chequeo">
          <ion-icon slot="start" [name]="icono(c.estado)" [color]="color(c.estado)"></ion-icon>
          <ion-label class="ion-text-wrap">
            <h3>{{ c.nombre }}</h3>
            <p>{{ c.detalle }}</p>
          </ion-label>
        </ion-item>

        <div class="acciones" *ngIf="!cargando">
          <ion-button fill="clear" size="small" (click)="verTodo = !verTodo" *ngIf="chequeos.length > 0">
            {{ verTodo ? 'Ver solo problemas' : 'Ver todo' }}
          </ion-button>
          <ion-button fill="clear" size="small" (click)="cargar()">
            <ion-icon slot="start" name="refresh-outline"></ion-icon> Revisar
          </ion-button>
          <ion-button fill="clear" size="small" (click)="enviar('probar-correo')" [disabled]="enviando">
            <ion-icon slot="start" name="mail-outline"></ion-icon> {{ enviando ? 'Enviando…' : 'Correo de prueba' }}
          </ion-button>
          <ion-button fill="clear" size="small" (click)="enviar('reporte-diario')" [disabled]="enviando">
            <ion-icon slot="start" name="document-text-outline"></ion-icon> Enviar reporte diario
          </ion-button>
        </div>
        <ion-note *ngIf="!cargando">Cada mañana llega a los responsables del sistema (Mantenimiento) un reporte con las sincronizaciones (sedes, áreas y cesados del .31) y estas revisiones.</ion-note>
      </ion-card-content>
    </ion-card>
  `,
  styles: [
    `
      .salud ion-card-title { display: flex; align-items: center; gap: 8px; font-size: 1.05rem; }
      .salud.con-problemas { border-left: 4px solid var(--ion-color-warning); }
      .chequeo { --padding-start: 0; }
      .chequeo h3 { font-weight: 600; }
      .acciones { display: flex; flex-wrap: wrap; gap: 4px; margin-top: 4px; }
    `,
  ],
})
export class SaludSistemaComponent implements OnInit {
  visible = false;
  cargando = false;
  enviando = false;
  verTodo = false;
  error = '';
  chequeos: Chequeo[] = [];
  estadoGeneral: Chequeo['estado'] = 'ok';

  constructor(
    private http: HttpClient,
    private auth: AuthService,
    private network: NetworkService,
    private toast: ToastController,
  ) {
    addIcons({ alertCircle, warning, checkmarkCircle, mailOutline, refreshOutline, documentTextOutline });
  }

  get problemas(): Chequeo[] {
    return this.chequeos.filter((c) => c.estado === 'error' || c.estado === 'advertencia');
  }

  ngOnInit(): void {
    this.visible = PERMISOS_SALUD.some((p) => this.auth.hasPermission(p));
    if (this.visible) void this.cargar();
  }

  private cabeceras(): HttpHeaders {
    const token = localStorage.getItem('auth_token');
    return new HttpHeaders({ Accept: 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) });
  }

  async cargar(): Promise<void> {
    if (!this.network.isOnline) {
      this.error = 'Sin conexión: no se puede revisar ahora.';
      return;
    }
    this.cargando = true;
    this.error = '';
    try {
      const r = await firstValueFrom(
        this.http
          .get<{ data: { estado: Chequeo['estado']; chequeos: Chequeo[]; sincronizaciones?: { tarea: string; estado: Chequeo['estado']; detalle: string }[] } }>(
            `${environment.apiUrl}/salud`, { headers: this.cabeceras() })
          .pipe(timeout(30000)),
      );
      const sincronizaciones: Chequeo[] = (r.data.sincronizaciones ?? []).map((s, i) => ({
        clave: `sincronizacion-${i}`, nombre: s.tarea, estado: s.estado, detalle: s.detalle,
      }));
      this.chequeos = [...sincronizaciones, ...r.data.chequeos];
      this.estadoGeneral = r.data.estado;
    } catch {
      this.error = 'No se pudo revisar la salud del sistema.';
    } finally {
      this.cargando = false;
    }
  }

  /** Correo de prueba (a quien lo pide) o el reporte diario (a los destinatarios). */
  async enviar(que: 'probar-correo' | 'reporte-diario'): Promise<void> {
    this.enviando = true;
    let mensaje = '';
    let ok = false;
    try {
      const r = await firstValueFrom(
        this.http
          .post<{ message: string }>(`${environment.apiUrl}/salud/${que}`, {}, { headers: this.cabeceras() })
          .pipe(timeout(60000)),
      );
      mensaje = r.message;
      ok = true;
    } catch (e: any) {
      mensaje = e?.error?.message ?? 'No se pudo enviar el correo.';
    } finally {
      this.enviando = false;
    }
    const t = await this.toast.create({ message: mensaje, duration: 5000, color: ok ? 'success' : 'danger', position: 'bottom' });
    await t.present();
  }

  icono(estado: Chequeo['estado']): string {
    return estado === 'error' ? 'alert-circle' : estado === 'advertencia' ? 'warning' : 'checkmark-circle';
  }

  color(estado: Chequeo['estado']): string {
    return estado === 'error' ? 'danger' : estado === 'advertencia' ? 'warning' : estado === 'ok' ? 'success' : 'medium';
  }
}

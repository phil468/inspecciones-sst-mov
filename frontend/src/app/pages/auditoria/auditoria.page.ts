import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { HttpParams } from '@angular/common/http';
import {
  IonBackButton,
  IonBadge,
  IonButtons,
  IonChip,
  IonContent,
  IonHeader,
  IonIcon,
  IonInfiniteScroll,
  IonInfiniteScrollContent,
  IonInput,
  IonItem,
  IonLabel,
  IonList,
  IonNote,
  IonSearchbar,
  IonSelect,
  IonSelectOption,
  IonSpinner,
  IonTitle,
  IonToolbar,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { closeCircleOutline, timeOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { formatoFechaHora } from '../../models/zona-horaria';
import { SelectorZonaComponent } from '../../components/selector-zona/selector-zona.component';

interface EntradaAuditoria {
  id: number;
  inspeccion_id: number;
  usuario?: string;
  accion: string;
  accion_nombre: string;
  detalle?: string;
  ip?: string;
  created_at: string;
  sede?: string;
  fecha_inspeccion?: string;
  inspeccion_borrada: boolean;
}

/** Historial de cambios de las inspecciones (solo administradores). */
@Component({
  selector: 'app-auditoria',
  standalone: true,
  imports: [
    CommonModule, FormsModule, IonHeader, IonToolbar, IonTitle, IonButtons, IonBackButton, IonContent,
    IonSearchbar, IonSelect, IonSelectOption, IonInput, IonList, IonItem, IonLabel, IonNote, IonBadge,
    IonChip, IonIcon, IonSpinner, IonInfiniteScroll, IonInfiniteScrollContent, SelectorZonaComponent,
  ],
  template: `
    <ion-header>
      <ion-toolbar color="primary">
        <ion-buttons slot="start"><ion-back-button defaultHref="/home"></ion-back-button></ion-buttons>
        <ion-title>Auditoría de inspecciones</ion-title>
        <ion-buttons slot="end"><app-selector-zona></app-selector-zona></ion-buttons>
      </ion-toolbar>
      <ion-toolbar color="primary">
        <ion-searchbar [(ngModel)]="q" (ionInput)="buscar()" [debounce]="400"
          placeholder="Buscar por usuario, sede o cambio..." aria-label="Buscar"></ion-searchbar>
      </ion-toolbar>
      <ion-toolbar class="filtros">
        <div class="fila">
          <ion-select [(ngModel)]="accion" (ionChange)="buscar()" interface="popover" aria-label="Acción" placeholder="Acción">
            <ion-select-option value="">Todas las acciones</ion-select-option>
            <ion-select-option *ngFor="let a of acciones" [value]="a.valor">{{ a.nombre }}</ion-select-option>
          </ion-select>
          <ion-input type="date" [(ngModel)]="desde" (ionChange)="buscar()" label="Desde" labelPlacement="stacked"></ion-input>
          <ion-input type="date" [(ngModel)]="hasta" (ionChange)="buscar()" label="Hasta" labelPlacement="stacked"></ion-input>
        </div>
        <ion-chip *ngIf="inspeccionId" (click)="quitarInspeccion()">
          <ion-label>Inspección #{{ inspeccionId }}</ion-label>
          <ion-icon name="close-circle-outline"></ion-icon>
        </ion-chip>
      </ion-toolbar>
    </ion-header>

    <ion-content>
      <div *ngIf="cargando && entradas.length === 0" class="centro"><ion-spinner></ion-spinner></div>
      <p *ngIf="error" class="error">{{ error }}</p>

      <ion-list *ngIf="entradas.length > 0">
        <ion-item *ngFor="let e of entradas" lines="full">
          <ion-label class="ion-text-wrap">
            <div class="cabecera">
              <ion-badge [color]="color(e.accion)">{{ e.accion_nombre }}</ion-badge>
              <span class="cuando"><ion-icon name="time-outline"></ion-icon> {{ fecha(e.created_at) }}</span>
            </div>
            <h3>
              <a href="javascript:void(0)" (click)="filtrarInspeccion(e.inspeccion_id)" title="Ver solo esta inspección">
                {{ e.sede || 'Sin sede' }} · inspección #{{ e.inspeccion_id }}
              </a>
              <span *ngIf="e.fecha_inspeccion" class="gris"> del {{ fecha(e.fecha_inspeccion) }}</span>
              <span *ngIf="e.inspeccion_borrada" class="borrada"> (eliminada)</span>
            </h3>
            <p class="quien">{{ e.usuario || 'Usuario desconocido' }}<span *ngIf="e.ip"> · {{ e.ip }}</span></p>
            <ul *ngIf="e.detalle" class="detalle">
              <li *ngFor="let linea of lineas(e.detalle)">{{ linea }}</li>
            </ul>
          </ion-label>
        </ion-item>
      </ion-list>

      <div *ngIf="!cargando && entradas.length === 0 && !error" class="vacio">
        <ion-note>No hay movimientos con estos filtros.</ion-note>
      </div>

      <ion-infinite-scroll (ionInfinite)="masEntradas($event)" [disabled]="pagina >= ultimaPagina">
        <ion-infinite-scroll-content loadingText="Cargando..."></ion-infinite-scroll-content>
      </ion-infinite-scroll>
    </ion-content>
  `,
  styles: [
    `
      .filtros .fila { display: flex; gap: 8px; padding: 0 8px; flex-wrap: wrap; align-items: end; }
      .filtros ion-select { min-width: 180px; }
      .filtros ion-input { max-width: 170px; }
      .centro, .vacio { display: flex; justify-content: center; padding: 32px; }
      .error { color: var(--ion-color-danger); padding: 16px; }
      .cabecera { display: flex; align-items: center; gap: 8px; margin-bottom: 4px; }
      .cuando { font-size: 12px; color: var(--ion-color-medium); display: inline-flex; align-items: center; gap: 4px; }
      h3 { font-weight: 600; font-size: 15px; }
      h3 a { color: var(--ion-color-primary); text-decoration: none; }
      .gris { color: var(--ion-color-medium); font-weight: 400; }
      .borrada { color: var(--ion-color-danger); font-weight: 400; }
      .quien { font-size: 13px; }
      .detalle { margin: 6px 0 0; padding-left: 18px; font-size: 13px; color: var(--ion-color-step-700, #444); }
      .detalle li { margin: 2px 0; }
    `,
  ],
})
export class AuditoriaPage implements OnInit {
  entradas: EntradaAuditoria[] = [];
  acciones: { valor: string; nombre: string }[] = [];
  q = '';
  accion = '';
  desde = '';
  hasta = '';
  inspeccionId: number | null = null;
  pagina = 1;
  ultimaPagina = 1;
  cargando = false;
  error = '';
  private pedido = 0;

  constructor(private api: ApiService, private route: ActivatedRoute) {
    addIcons({ closeCircleOutline, timeOutline });
  }

  ngOnInit() {
    const id = Number(this.route.snapshot.queryParamMap.get('inspeccion'));
    this.inspeccionId = id > 0 ? id : null;
    void this.cargar(true);
  }

  buscar() {
    void this.cargar(true);
  }

  filtrarInspeccion(id: number) {
    this.inspeccionId = id;
    void this.cargar(true);
  }

  quitarInspeccion() {
    this.inspeccionId = null;
    void this.cargar(true);
  }

  async masEntradas(evento: any) {
    await this.cargar(false);
    evento.target.complete();
  }

  fecha(valor?: string) {
    return formatoFechaHora(valor, '');
  }

  lineas(detalle: string) {
    return detalle.split('\n');
  }

  color(accion: string) {
    switch (accion) {
      case 'creada':
        return 'success';
      case 'eliminada':
      case 'foto_final_rechazada':
        return 'danger';
      case 'foto_final_aprobada':
        return 'success';
      case 'actualizada':
        return 'primary';
      default:
        return 'medium';
    }
  }

  private async cargar(desdeCero: boolean) {
    const numero = ++this.pedido;
    if (desdeCero) {
      this.pagina = 1;
    } else {
      if (this.pagina >= this.ultimaPagina) return;
      this.pagina++;
    }
    let params = new HttpParams().set('page', this.pagina).set('per_page', 50);
    if (this.q.trim()) params = params.set('q', this.q.trim());
    if (this.accion) params = params.set('accion', this.accion);
    if (this.desde) params = params.set('desde', this.desde);
    if (this.hasta) params = params.set('hasta', this.hasta);
    if (this.inspeccionId) params = params.set('inspeccion_id', this.inspeccionId);

    this.cargando = true;
    this.error = '';
    try {
      const r: any = await this.api.get('/auditoria/inspecciones', params);
      if (numero !== this.pedido) return; // llegó otra búsqueda más nueva
      this.entradas = desdeCero ? r.data : [...this.entradas, ...r.data];
      this.acciones = r.acciones ?? this.acciones;
      this.ultimaPagina = r.pagination?.last_page ?? 1;
    } catch (e: any) {
      if (numero !== this.pedido) return;
      this.error = e?.status === 403 ? 'Solo los administradores pueden ver la auditoría.' : 'No se pudo cargar la auditoría.';
    } finally {
      if (numero === this.pedido) this.cargando = false;
    }
  }
}

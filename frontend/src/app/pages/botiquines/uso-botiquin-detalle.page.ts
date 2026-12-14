import { Component, ElementRef, CUSTOM_ELEMENTS_SCHEMA, OnInit } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { IonicModule, NavController } from '@ionic/angular';
import { AlertController, ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { ESTADOS_USO, fechaHoraLima, mensajeDeError, UsoBotiquin } from './botiquin.model';
import { addIcons } from 'ionicons';
import { helpCircleOutline } from 'ionicons/icons';
import { RecorridoService } from '../../services/recorrido.service';
import { RECORRIDO_USO } from './recorridos';

/** Un uso registrado desde el QR: la inspectora lo valida o lo rechaza con un motivo. */
@Component({
  selector: 'app-uso-botiquin-detalle',
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule],
  template: `
    <ion-header>
      <ion-toolbar color="primary">
        <ion-buttons slot="start"><ion-back-button defaultHref="/inspeccion-botiquines" text=""></ion-back-button></ion-buttons>
        <ion-title>Uso de botiquín</ion-title>
        <ion-buttons slot="end" *ngIf="uso">
          <ion-button data-ayuda="ayuda" (click)="ayuda()" title="Cómo funciona" aria-label="Ver cómo funciona esta pantalla">
            <ion-icon slot="icon-only" name="help-circle-outline"></ion-icon>
          </ion-button>
        </ion-buttons>
      </ion-toolbar>
    </ion-header>
    <ion-content>
      <div class="lista-cargando" *ngIf="!uso && cargando"><ion-spinner name="crescent"></ion-spinner></div>
      <ng-container *ngIf="uso as u">
        <ion-list>
          <ion-item>
            <ion-label class="ion-text-wrap">
              <h2><strong>{{ u.codigo }}</strong></h2>
              <p>{{ u.botiquin_descripcion }}</p>
            </ion-label>
            <ion-badge slot="end" [color]="estados[u.estado].color">{{ estados[u.estado].texto }}</ion-badge>
          </ion-item>
          <ion-item data-ayuda="persona">
            <ion-label class="ion-text-wrap">
              <p>Registrado por</p>
              <h2>{{ u.persona }}</h2>
              <p>{{ u.cargo ? u.cargo + ' · ' : '' }}{{ fechaHora(u.created_at) }}</p>
            </ion-label>
          </ion-item>
          <ion-item data-ayuda="motivo">
            <ion-label class="ion-text-wrap"><p>Para qué se usó</p><h2>{{ u.descripcion }}</h2></ion-label>
          </ion-item>
          <ion-list-header><ion-label>Insumos usados</ion-label></ion-list-header>
          <ion-item *ngFor="let i of u.items">
            <ion-label class="ion-text-wrap">{{ i.nombre_insumo }}</ion-label>
            <ion-text slot="end"><strong>{{ i.cantidad }}</strong></ion-text>
          </ion-item>
          <ion-item *ngIf="u.estado !== 'pendiente'" lines="none">
            <ion-label class="ion-text-wrap">
              <p>{{ estados[u.estado].texto }} por {{ u.validado_por || 'un usuario' }} · {{ fechaHora(u.validado_at!) }}</p>
              <p *ngIf="u.motivo_rechazo">Motivo: {{ u.motivo_rechazo }}</p>
            </ion-label>
          </ion-item>
        </ion-list>
        <div class="ion-padding" data-ayuda="resolver" *ngIf="u.estado === 'pendiente' && puedeValidar">
          <ion-button expand="block" (click)="validar()" [disabled]="guardando">Validar</ion-button>
          <ion-button expand="block" fill="outline" color="danger" (click)="rechazar()" [disabled]="guardando">Rechazar</ion-button>
        </div>
      </ng-container>
    </ion-content>
  `,
})
export class UsoBotiquinDetallePage implements OnInit {
  uso: UsoBotiquin | null = null;
  cargando = true;
  guardando = false;
  readonly estados = ESTADOS_USO;
  readonly fechaHora = fechaHoraLima;
  private id = 0;

  constructor(
    private route: ActivatedRoute,
    private api: ApiService,
    private auth: AuthService,
    private nav: NavController,
    private alertCtrl: AlertController,
    private toastCtrl: ToastController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ helpCircleOutline });
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-uso', this.host.nativeElement, RECORRIDO_USO);
  }

  get puedeValidar(): boolean {
    return this.auth.hasPermission('botiquines.validar');
  }

  async ngOnInit() {
    this.id = Number(this.route.snapshot.paramMap.get('id'));
    await this.cargar();
  }

  private async cargar() {
    try {
      this.uso = (await this.api.get<any>(`botiquin-usos/${this.id}`)).data;
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo cargar el registro', 'danger');
    } finally {
      this.cargando = false;
    }
  }

  async validar() {
    await this.resolver('validar', {});
  }

  async rechazar() {
    const a = await this.alertCtrl.create({
      header: 'Rechazar uso',
      message: 'Escribe el motivo.',
      inputs: [{ name: 'motivo', type: 'textarea', placeholder: 'Motivo', attributes: { maxlength: 500 } }],
      buttons: [
        { text: 'Cancelar', role: 'cancel' },
        {
          text: 'Rechazar',
          role: 'destructive',
          handler: (d) => {
            const motivo = (d.motivo ?? '').trim();
            if (!motivo) {
              this.toast('Escribe el motivo', 'warning');
              return false;
            }
            void this.resolver('rechazar', { motivo });
            return true;
          },
        },
      ],
    });
    await a.present();
  }

  private async resolver(accion: 'validar' | 'rechazar', cuerpo: object) {
    this.guardando = true;
    try {
      const r = await this.api.post<any>(`botiquin-usos/${this.id}/${accion}`, cuerpo);
      this.toast(r?.message, 'success');
      this.nav.navigateBack('/inspeccion-botiquines');
    } catch (e: any) {
      this.toast(mensajeDeError(e, 'No se pudo guardar'), 'danger');
      if (e?.status === 409) await this.cargar();
    } finally {
      this.guardando = false;
    }
  }

  private async toast(message: string, color: string) {
    const t = await this.toastCtrl.create({ message, duration: 3000, position: 'bottom', color });
    await t.present();
  }
}

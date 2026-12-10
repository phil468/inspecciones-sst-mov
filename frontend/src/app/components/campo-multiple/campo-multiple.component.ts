import { Component, forwardRef, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import {
  IonButton, IonButtons, IonCheckbox, IonContent, IonFooter, IonHeader, IonIcon, IonItem, IonLabel, IonList, IonModal,
  IonNote, IonSearchbar, IonTitle, IonToolbar,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { chevronDownOutline, closeOutline } from 'ionicons/icons';
import { OpcionBuscable } from '../campo-buscable/campo-buscable.component';
import { normalizar } from '../lista-catalogo/filtro-catalogo';

/**
 * Campo para elegir varias opciones. Desde `minimoBuscador` opciones muestra un buscador; lo ya
 * marcado se conserva aunque el filtro lo oculte. Funciona con ngModel y formControlName.
 */
@Component({
  selector: 'app-campo-multiple',
  standalone: true,
  imports: [
    CommonModule, IonItem, IonLabel, IonNote, IonIcon, IonModal, IonHeader, IonFooter, IonToolbar, IonTitle,
    IonButtons, IonButton, IonContent, IonSearchbar, IonList, IonCheckbox,
  ],
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => CampoMultipleComponent), multi: true }],
  template: `
    <ion-item [button]="!deshabilitado" [disabled]="deshabilitado" (click)="abrir()" [detail]="false">
      <ion-label class="ion-text-wrap">
        <p class="etiqueta">{{ label }}</p>
        <h3 *ngIf="texto; else vacio">{{ texto }}</h3>
        <ng-template #vacio><ion-note>{{ placeholder }}</ion-note></ng-template>
      </ion-label>
      <ion-icon slot="end" name="chevron-down-outline" color="medium"></ion-icon>
    </ion-item>

    <ion-modal [isOpen]="abierto" (didDismiss)="abierto = false">
      <ng-template>
        <ion-header>
          <ion-toolbar color="primary">
            <ion-title>{{ label }}</ion-title>
            <ion-buttons slot="end">
              <ion-button (click)="abierto = false" aria-label="Cerrar sin cambiar">
                <ion-icon slot="icon-only" name="close-outline"></ion-icon>
              </ion-button>
            </ion-buttons>
          </ion-toolbar>
          <ion-toolbar *ngIf="opciones.length >= minimoBuscador">
            <ion-searchbar placeholder="Buscar..." [debounce]="100" aria-label="Buscar"
              (ionInput)="filtro = $any($event).detail.value || ''"></ion-searchbar>
          </ion-toolbar>
        </ion-header>
        <ion-content>
          <ion-list>
            <ion-item *ngFor="let o of filtradas; trackBy: porValor">
              <ion-checkbox class="ion-text-wrap" labelPlacement="end" justify="start" [checked]="marcados.has(o.valor)"
                (ionChange)="marcar(o.valor, $any($event).detail.checked)">{{ o.texto }}</ion-checkbox>
            </ion-item>
            <ion-item *ngIf="filtradas.length === 0" lines="none">
              <ion-label>Sin resultados para «{{ filtro }}»</ion-label>
            </ion-item>
          </ion-list>
        </ion-content>
        <ion-footer>
          <ion-toolbar class="ion-padding-horizontal">
            <ion-button expand="block" (click)="aceptar()">
              Aceptar{{ marcados.size ? ' (' + marcados.size + ')' : '' }}
            </ion-button>
          </ion-toolbar>
        </ion-footer>
      </ng-template>
    </ion-modal>
  `,
  styles: [`
    .etiqueta { font-size: 12px; margin-bottom: 4px; }
    h3 { font-size: 16px; margin: 0; }
    ion-checkbox::part(label) { white-space: normal; margin-top: 10px; margin-bottom: 10px; }
  `],
})
export class CampoMultipleComponent implements ControlValueAccessor {
  @Input() label = '';
  @Input() placeholder = 'Elige uno o varios';
  @Input() opciones: OpcionBuscable[] = [];
  /** Con menos opciones no hace falta buscar. */
  @Input() minimoBuscador = 5;

  valor: any[] = [];
  marcados = new Set<any>();
  filtro = '';
  abierto = false;
  deshabilitado = false;
  private cambio: (v: any[]) => void = () => {};
  private tocado: () => void = () => {};

  constructor() {
    addIcons({ chevronDownOutline, closeOutline });
  }

  get filtradas(): OpcionBuscable[] {
    const q = normalizar(this.filtro);
    return q ? this.opciones.filter((o) => normalizar(o.texto).includes(q)) : this.opciones;
  }

  get texto(): string {
    return this.opciones.filter((o) => this.valor.includes(o.valor)).map((o) => o.texto).join(', ');
  }

  porValor = (_: number, o: OpcionBuscable) => o.valor;

  abrir() {
    if (this.deshabilitado) return;
    this.marcados = new Set(this.valor);
    this.filtro = '';
    this.abierto = true;
  }

  marcar(valor: any, si: boolean) {
    if (si) this.marcados.add(valor);
    else this.marcados.delete(valor);
  }

  aceptar() {
    this.valor = this.opciones.map((o) => o.valor).filter((v) => this.marcados.has(v));
    this.cambio(this.valor);
    this.tocado();
    this.abierto = false;
  }

  writeValue(v: any[]): void {
    this.valor = Array.isArray(v) ? v : [];
  }
  registerOnChange(fn: any): void {
    this.cambio = fn;
  }
  registerOnTouched(fn: any): void {
    this.tocado = fn;
  }
  setDisabledState(d: boolean): void {
    this.deshabilitado = d;
  }
}

import { Component, EventEmitter, forwardRef, Input, Output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import {
  IonButton,
  IonButtons,
  IonContent,
  IonHeader,
  IonIcon,
  IonItem,
  IonLabel,
  IonList,
  IonModal,
  IonNote,
  IonSearchbar,
  IonTitle,
  IonToolbar,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { checkmarkOutline, chevronDownOutline, closeOutline, createOutline } from 'ionicons/icons';

export interface OpcionBuscable {
  valor: any;
  texto: string;
}

/** Valor que emite la opción «Otro (escribir)». */
export const VALOR_OTRO = '__otro__';

/** Sin tildes ni mayúsculas, para buscar «chilca» y encontrar «CHILCA» o «Chilcá». */
function normalizar(texto: string): string {
  return texto.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase().trim();
}

/**
 * Campo de selección con buscador: muestra el valor elegido y, al tocarlo, abre una lista
 * ordenada alfabéticamente con un cuadro de búsqueda. Funciona con formControlName y ngModel.
 * Con `opcionOtro` agrega al final una opción para escribir un valor que no está en la lista.
 */
@Component({
  selector: 'app-campo-buscable',
  standalone: true,
  imports: [
    CommonModule, IonItem, IonLabel, IonNote, IonIcon, IonModal, IonHeader, IonToolbar, IonTitle,
    IonButtons, IonButton, IonContent, IonSearchbar, IonList,
  ],
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => CampoBuscableComponent), multi: true }],
  template: `
    <button *ngIf="compacto; else campoNormal" type="button" class="campo-compacto" [disabled]="deshabilitado"
      (click)="abrir()" [attr.aria-label]="label">
      <span>{{ textoElegido || placeholder }}</span>
      <ion-icon name="chevron-down-outline" aria-hidden="true"></ion-icon>
    </button>
    <ng-template #campoNormal>
    <ion-item [button]="!deshabilitado" [disabled]="deshabilitado" (click)="abrir()" [detail]="false">
      <ion-label class="ion-text-wrap">
        <p class="etiqueta">{{ label }}</p>
        <h3 *ngIf="textoElegido; else vacio">{{ textoElegido }}</h3>
        <ng-template #vacio><ion-note>{{ placeholder }}</ion-note></ng-template>
      </ion-label>
      <ion-icon slot="end" name="chevron-down-outline" color="medium"></ion-icon>
    </ion-item>
    </ng-template>

    <ion-modal [isOpen]="abierto" (didDismiss)="cerrar()" (didPresent)="enfocar()">
      <ng-template>
        <ion-header>
          <ion-toolbar color="primary">
            <ion-title>{{ label }}</ion-title>
            <ion-buttons slot="end">
              <ion-button (click)="cerrar()" aria-label="Cerrar">
                <ion-icon slot="icon-only" name="close-outline"></ion-icon>
              </ion-button>
            </ion-buttons>
          </ion-toolbar>
          <ion-toolbar>
            <ion-searchbar #buscador placeholder="Buscar..." [debounce]="100" (ionInput)="filtro = $any($event).detail.value || ''"
              aria-label="Buscar"></ion-searchbar>
          </ion-toolbar>
        </ion-header>
        <ion-content>
          <ion-list>
            <ion-item *ngIf="opcionTodas && !filtro" button [detail]="false" (click)="elegir(valorTodas)">
              <ion-label>{{ opcionTodas }}</ion-label>
              <ion-icon *ngIf="valor === valorTodas" slot="end" name="checkmark-outline" color="primary"></ion-icon>
            </ion-item>
            <ion-item *ngFor="let o of filtradas; trackBy: porValor" button [detail]="false" (click)="elegir(o.valor)">
              <ion-label class="ion-text-wrap">{{ o.texto }}</ion-label>
              <ion-icon *ngIf="o.valor === valor" slot="end" name="checkmark-outline" color="primary"></ion-icon>
            </ion-item>
            <ion-item *ngIf="opcionOtro" button [detail]="false" (click)="elegir(valorOtro)">
              <ion-icon slot="start" name="create-outline" color="medium"></ion-icon>
              <ion-label>{{ opcionOtro }}</ion-label>
              <ion-icon *ngIf="valor === valorOtro" slot="end" name="checkmark-outline" color="primary"></ion-icon>
            </ion-item>
            <ion-item *ngIf="filtradas.length === 0" lines="none">
              <ion-label color="medium">Sin resultados para «{{ filtro }}»</ion-label>
            </ion-item>
          </ion-list>
        </ion-content>
      </ng-template>
    </ion-modal>
  `,
  styles: [
    `
      .etiqueta { font-size: 12px; margin-bottom: 4px; }
      h3 { font-size: 16px; margin: 0; }
      /* Píldora como los filtros de las listas (src/theme/listas.scss, .barra-filtros). */
      .campo-compacto {
        display: flex; align-items: center; justify-content: space-between; gap: 6px; width: 100%;
        min-height: 36px; padding: 0 12px; border: 1px solid var(--ion-color-step-250, #d0d4dc); border-radius: 18px;
        color: var(--ion-text-color); background: transparent; font: inherit; font-size: 14px;
        text-align: left; cursor: pointer;
      }
      :host(.activo) .campo-compacto {
        border-color: var(--ion-color-primary); color: var(--ion-color-primary); font-weight: 600;
      }
      .campo-compacto span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
      .campo-compacto ion-icon { flex-shrink: 0; color: var(--ion-color-medium); }
    `,
  ],
})
export class CampoBuscableComponent implements ControlValueAccessor {
  @Input() label = '';
  @Input() placeholder = 'Seleccione';
  /** Texto de la opción para escribir a mano (p. ej. «Otro (escribir)»). Sin texto, no se muestra. */
  @Input() opcionOtro?: string;
  /** Texto a mostrar cuando el valor elegido no está en la lista (p. ej. un área desactivada). */
  @Input() textoSinOpcion?: string;
  @Input() set disabled(v: boolean) {
    this.deshabilitadoPorEntrada = !!v;
  }
  @Input() set opciones(lista: OpcionBuscable[] | null | undefined) {
    this.ordenadas = [...(lista ?? [])].sort((a, b) =>
      a.texto.localeCompare(b.texto, 'es', { sensitivity: 'base', numeric: true }),
    );
  }
  /** Botón compacto (para barras de filtros) en lugar de un ion-item con etiqueta. */
  @Input() compacto = false;
  /** Opción fija al inicio de la lista (p. ej. «Todas las sedes») con el valor `valorTodas`. */
  @Input() opcionTodas?: string;
  @Input() valorTodas: any = 'all';
  @Output() cambio = new EventEmitter<any>();

  readonly valorOtro = VALOR_OTRO;
  ordenadas: OpcionBuscable[] = [];
  valor: any = null;
  filtro = '';
  abierto = false;
  private deshabilitadoPorEntrada = false;
  private deshabilitadoPorForm = false;
  private alCambiar: (v: any) => void = () => {};
  private alTocar: () => void = () => {};

  constructor() {
    addIcons({ chevronDownOutline, closeOutline, checkmarkOutline, createOutline });
  }

  get deshabilitado(): boolean {
    return this.deshabilitadoPorEntrada || this.deshabilitadoPorForm;
  }

  get filtradas(): OpcionBuscable[] {
    const f = normalizar(this.filtro);
    return f ? this.ordenadas.filter((o) => normalizar(o.texto).includes(f)) : this.ordenadas;
  }

  get textoElegido(): string {
    if (this.valor === null || this.valor === undefined || this.valor === '') return '';
    if (this.valor === VALOR_OTRO) return this.opcionOtro ?? '';
    if (this.opcionTodas && this.valor === this.valorTodas) return this.opcionTodas;
    return this.ordenadas.find((o) => o.valor === this.valor)?.texto ?? this.textoSinOpcion ?? '';
  }

  porValor = (_: number, o: OpcionBuscable) => o.valor;

  abrir() {
    if (this.deshabilitado) return;
    this.filtro = '';
    this.abierto = true;
  }

  cerrar() {
    if (!this.abierto) return;
    this.abierto = false;
    this.alTocar();
  }

  enfocar() {
    // En el teléfono no se abre el teclado sin que el usuario toque el buscador.
    if (window.matchMedia('(pointer: fine)').matches) {
      (document.querySelector('ion-modal ion-searchbar') as any)?.setFocus?.();
    }
  }

  elegir(valor: any) {
    this.valor = valor;
    this.alCambiar(valor);
    this.cambio.emit(valor);
    this.cerrar();
  }

  writeValue(valor: any): void {
    this.valor = valor;
  }
  registerOnChange(fn: (v: any) => void): void {
    this.alCambiar = fn;
  }
  registerOnTouched(fn: () => void): void {
    this.alTocar = fn;
  }
  setDisabledState(deshabilitado: boolean): void {
    this.deshabilitadoPorForm = deshabilitado;
  }
}

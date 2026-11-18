import { Component, EventEmitter, OnDestroy, Output } from '@angular/core';
import { CommonModule } from '@angular/common';
import {
  IonSearchbar,
  IonList,
  IonItem,
  IonLabel,
  IonNote,
  IonSpinner,
  IonIcon,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { cloudOfflineOutline, searchOutline } from 'ionicons/icons';
import { Subject, Subscription, debounceTime, distinctUntilChanged } from 'rxjs';
import { DirectorioService, PersonaDirectorio, ResultadoDirectorio } from '../../services/directorio.service';

/**
 * Busca en el directorio de personal de la empresa por DNI o nombre (en cualquier orden) y avisa
 * cuál se eligió. En línea consulta la API; sin conexión, la copia cifrada del dispositivo.
 */
@Component({
  selector: 'app-buscador-directorio',
  standalone: true,
  imports: [CommonModule, IonSearchbar, IonList, IonItem, IonLabel, IonNote, IonSpinner, IonIcon],
  template: `
    <div class="buscador">
      <ion-searchbar
        placeholder="Buscar en el directorio por DNI o nombre"
        [debounce]="0"
        (ionInput)="escribir($event.detail.value ?? '')"
        (ionClear)="escribir('')"
        inputmode="search"
        autocomplete="off"
      ></ion-searchbar>

      <div class="estado" *ngIf="buscando"><ion-spinner name="dots"></ion-spinner></div>

      <ion-note class="aviso" *ngIf="resultado?.origen === 'local'">
        <ion-icon name="cloud-offline-outline"></ion-icon> Sin conexión: resultados de la copia guardada en este dispositivo.
      </ion-note>
      <ion-note class="aviso" color="medium" *ngIf="resultado?.mensaje">{{ resultado?.mensaje }}</ion-note>
      <ion-note class="aviso" color="medium" *ngIf="sinResultados">
        No se encontró a nadie. Prueba con el DNI o con apellido y nombre.
      </ion-note>

      <ion-list *ngIf="resultado?.personas?.length" lines="full">
        <ion-item button detail="false" *ngFor="let p of resultado!.personas" (click)="elegir(p)">
          <ion-label>
            <h3>{{ p.apellido_paterno }} {{ p.apellido_materno }}, {{ p.nombres }}</h3>
            <p>DNI {{ p.documento }}<span *ngIf="p.puesto"> · {{ p.puesto }}</span></p>
            <p *ngIf="p.sede || p.area">{{ p.sede }}<span *ngIf="p.sede && p.area"> · </span>{{ p.area }}</p>
          </ion-label>
        </ion-item>
      </ion-list>
    </div>
  `,
  styles: [
    `
      .buscador { padding: 8px 8px 0; }
      .estado { display: flex; justify-content: center; padding: 4px; }
      .aviso { display: flex; align-items: center; gap: 6px; padding: 4px 12px 8px; font-size: 0.85rem; }
      ion-list { max-height: 320px; overflow-y: auto; margin: 0 8px 8px; border-radius: 8px; }
      h3 { font-weight: 600; text-transform: capitalize; }
    `,
  ],
})
export class BuscadorDirectorioComponent implements OnDestroy {
  @Output() seleccionar = new EventEmitter<PersonaDirectorio>();

  resultado: ResultadoDirectorio | null = null;
  buscando = false;
  private texto = '';
  private consultas = new Subject<string>();
  private suscripcion: Subscription;
  private turno = 0;

  constructor(private directorio: DirectorioService) {
    addIcons({ cloudOfflineOutline, searchOutline });
    this.suscripcion = this.consultas
      .pipe(debounceTime(300), distinctUntilChanged())
      .subscribe((q) => this.buscar(q));
  }

  get sinResultados(): boolean {
    return !this.buscando && !this.resultado?.mensaje && this.resultado?.origen !== 'ninguno'
      && this.resultado?.personas.length === 0 && this.texto.trim().length >= 2;
  }

  escribir(valor: string): void {
    this.texto = valor;
    if (valor.trim().length < 2) {
      this.resultado = null;
      this.turno++;
      this.buscando = false;
    }
    this.consultas.next(valor.trim());
  }

  private async buscar(q: string): Promise<void> {
    if (q.length < 2) return;
    const turno = ++this.turno; // solo vale la respuesta de la última búsqueda
    this.buscando = true;
    try {
      const r = await this.directorio.buscar(q, 15);
      if (turno === this.turno) this.resultado = r;
    } finally {
      if (turno === this.turno) this.buscando = false;
    }
  }

  elegir(persona: PersonaDirectorio): void {
    this.seleccionar.emit(persona);
    this.resultado = null;
  }

  ngOnDestroy(): void {
    this.suscripcion.unsubscribe();
  }
}

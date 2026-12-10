import { CommonModule } from '@angular/common';
import { AfterViewInit, Component, ElementRef, EventEmitter, HostListener, Input, OnDestroy, Output, ViewChild } from '@angular/core';

/** Un paso del tutorial. Sin `selector`, la tarjeta va al centro de la pantalla. */
export interface PasoRecorrido {
  /** Elemento que se resalta, dentro de la página. Si no está visible, el paso se omite. */
  selector?: string;
  titulo: string;
  texto: string;
}

/** Tutorial sobre la pantalla: resalta un elemento por paso. Solo explica: bloquea la página y no cambia datos. */
@Component({
  selector: 'app-recorrido',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './recorrido.component.html',
  styleUrls: ['./recorrido.component.scss'],
})
export class RecorridoComponent implements AfterViewInit, OnDestroy {
  @Input() pasos: PasoRecorrido[] = [];
  @Input() raiz!: HTMLElement;
  /** Empieza preguntando si quiere ver el tutorial. */
  @Input() ofrecer = false;
  @Output() cerrar = new EventEmitter<void>();
  @ViewChild('tarjeta') tarjeta!: ElementRef<HTMLElement>;
  @ViewChild('principal') principal!: ElementRef<HTMLButtonElement>;

  indice = 0;
  listo = false;
  foco: { top: number; left: number; width: number; height: number } | null = null;
  posicion = { top: 0, left: 0 };
  private espera?: ReturnType<typeof setTimeout>;

  get paso(): PasoRecorrido {
    return this.pasos[this.indice];
  }

  get ultimo(): boolean {
    return this.indice === this.pasos.length - 1;
  }

  /** Primer elemento visible: Ionic deja en el DOM las páginas anteriores, ocultas. */
  static buscar(raiz: HTMLElement, selector: string): HTMLElement | null {
    return Array.from(raiz.querySelectorAll<HTMLElement>(selector)).find((e) => {
      const r = e.getBoundingClientRect();
      return r.width > 0 && r.height > 0;
    }) ?? null;
  }

  ngAfterViewInit() {
    this.mostrar();
  }

  ngOnDestroy() {
    clearTimeout(this.espera);
  }

  empezar() {
    this.ofrecer = false;
    this.mostrar();
  }

  mover(delta: number) {
    if (delta > 0 && this.ultimo) {
      this.cerrar.emit();
      return;
    }
    this.indice = Math.max(0, this.indice + delta);
    this.mostrar();
  }

  private get objetivo(): HTMLElement | null {
    return !this.ofrecer && this.paso.selector ? RecorridoComponent.buscar(this.raiz, this.paso.selector) : null;
  }

  private mostrar() {
    const el = this.objetivo;
    // Lo de la cabecera ya está a la vista; desplazarlo movería la página entera.
    if (el?.closest('ion-content')) el.scrollIntoView({ block: 'center' });
    clearTimeout(this.espera);
    this.espera = setTimeout(() => {
      this.ubicar();
      this.listo = true;
      // Tras pintar: un elemento invisible no puede recibir el foco.
      this.espera = setTimeout(() => this.principal.nativeElement.focus({ preventScroll: true }), 30);
    }, 120);
  }

  @HostListener('window:resize')
  ubicar() {
    const margen = 12, borde = 6;
    const ancho = window.innerWidth, alto = window.innerHeight;
    const t = this.tarjeta.nativeElement.getBoundingClientRect();
    const r = this.objetivo?.getBoundingClientRect();
    if (!r) {
      this.foco = null;
      this.posicion = { top: Math.max(margen, (alto - t.height) / 2), left: (ancho - t.width) / 2 };
      return;
    }
    const top = Math.max(2, r.top - borde), left = Math.max(2, r.left - borde);
    const abajo = Math.min(alto - 2, r.bottom + borde), derecha = Math.min(ancho - 2, r.right + borde);
    this.foco = { top, left, width: derecha - left, height: abajo - top };
    // Debajo si cabe; si no, encima; si tampoco, pegada al borde con más espacio.
    const debajo = abajo + margen, encima = top - margen - t.height;
    const y = debajo + t.height <= alto - margen ? debajo : encima >= margen ? encima
      : alto - abajo > top ? alto - t.height - margen : margen;
    const x = r.left + r.width / 2 - t.width / 2;
    this.posicion = { top: y, left: Math.max(margen, Math.min(x, ancho - t.width - margen)) };
  }

  @HostListener('document:keydown', ['$event'])
  tecla(e: KeyboardEvent) {
    if (e.key === 'Escape') {
      e.preventDefault();
      this.cerrar.emit();
    } else if (e.key === 'Tab') {
      // El foco no sale de la tarjeta.
      const botones = Array.from(this.tarjeta.nativeElement.querySelectorAll('button'));
      const i = botones.indexOf(document.activeElement as HTMLButtonElement);
      e.preventDefault();
      botones[(i + (e.shiftKey ? -1 : 1) + botones.length) % botones.length]?.focus();
    }
  }
}

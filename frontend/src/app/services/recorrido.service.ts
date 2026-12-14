import { ApplicationRef, ComponentRef, createComponent, EnvironmentInjector, Injectable, NgZone } from '@angular/core';
import { App } from '@capacitor/app';
import { Capacitor, PluginListenerHandle } from '@capacitor/core';
import { NavigationStart, Router } from '@angular/router';
import { Platform } from '@ionic/angular/standalone';
import { Subscription } from 'rxjs';
import { PasoRecorrido, RecorridoComponent } from '../components/recorrido/recorrido.component';
import { AuthService } from './auth.service';

/** Tutoriales de pantalla: se abren con el «?» y se ofrecen una sola vez por usuario y dispositivo. */
@Injectable({ providedIn: 'root' })
export class RecorridoService {
  private actual: ComponentRef<RecorridoComponent> | null = null;
  private subs: Subscription | null = null;
  private focoPrevio: HTMLElement | null = null;
  private atrasAndroid: Promise<PluginListenerHandle> | null = null;

  constructor(
    private app: ApplicationRef,
    private injector: EnvironmentInjector,
    private auth: AuthService,
    private platform: Platform,
    private router: Router,
    private zone: NgZone,
  ) {}

  iniciar(clave: string, raiz: HTMLElement, pasos: PasoRecorrido[]) {
    this.marcarVisto(clave);
    this.abrir(raiz, pasos, false);
  }

  /** La primera vez pregunta si quiere verlo; después ya no insiste. */
  ofrecer(clave: string, raiz: HTMLElement, pasos: PasoRecorrido[]) {
    if (localStorage.getItem(this.claveDe(clave))) return;
    // Espera a que termine la transición de la página.
    setTimeout(() => {
      const visible = raiz.isConnected && raiz.getBoundingClientRect().width > 0;
      // Con otra ventana abierta no se interrumpe: se ofrecerá la próxima vez.
      const ocupado = !!document.querySelector('ion-alert, ion-loading, ion-action-sheet, ion-modal.show-modal');
      if (visible && !ocupado && this.abrir(raiz, pasos, true)) this.marcarVisto(clave);
    }, 700);
  }

  private abrir(raiz: HTMLElement, pasos: PasoRecorrido[], ofrecer: boolean): boolean {
    const visibles = pasos.filter((p) => !p.selector || RecorridoComponent.buscar(raiz, p.selector));
    if (this.actual || !visibles.length) return false;
    this.focoPrevio = document.activeElement as HTMLElement | null;
    const ref = createComponent(RecorridoComponent, { environmentInjector: this.injector });
    ref.setInput('pasos', visibles);
    ref.setInput('raiz', raiz);
    ref.setInput('ofrecer', ofrecer);
    this.subs = ref.instance.cerrar.subscribe(() => this.cerrar());
    this.subs.add(this.router.events.subscribe((e) => e instanceof NavigationStart && this.cerrar()));
    this.subs.add(this.platform.backButton.subscribeWithPriority(300, () => this.cerrar()));
    // En la app, Platform.backButton depende de ion-app, que en producción no se registra: sin esto
    // el botón atrás de Android volvía a la página anterior. Mientras haya un oyente, Capacitor no
    // navega; se quita al cerrar y el botón vuelve a funcionar como siempre.
    if (Capacitor.isNativePlatform()) {
      this.atrasAndroid = App.addListener('backButton', () => this.zone.run(() => this.cerrar()));
    }
    this.actual = ref;
    document.body.appendChild(ref.location.nativeElement);
    this.app.attachView(ref.hostView);
    return true;
  }

  private cerrar() {
    this.subs?.unsubscribe();
    this.atrasAndroid?.then((h) => h.remove());
    this.atrasAndroid = null;
    this.actual?.destroy();
    this.subs = this.actual = null;
    this.focoPrevio?.focus?.({ preventScroll: true });
    this.focoPrevio = null;
  }

  private marcarVisto(clave: string) {
    localStorage.setItem(this.claveDe(clave), '1');
  }

  private claveDe(clave: string): string {
    return `recorrido_${clave}_${this.auth.currentUserValue?.id ?? 0}`;
  }
}

import { Component, ElementRef, CUSTOM_ELEMENTS_SCHEMA, OnInit } from '@angular/core';
import { IonicModule, NavController } from '@ionic/angular';
import { ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { addIcons } from 'ionicons';
import { peopleOutline, helpCircleOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { ListaVaciaComponent } from '../../components/lista-catalogo/lista-vacia.component';
import { AvisoSinConexionComponent } from '../../components/lista-catalogo/aviso-sin-conexion.component';
import { CampoMultipleComponent } from '../../components/campo-multiple/campo-multiple.component';
import { OpcionBuscable } from '../../components/campo-buscable/campo-buscable.component';
import { Botiquin, hoyLima, mensajeDeError } from './botiquin.model';
import { RecorridoService } from '../../services/recorrido.service';
import { RECORRIDO_HABILITAR } from './recorridos';

interface PersonaBuscada {
  /** Null si viene del directorio de la empresa y aún no está en el personal de la app. */
  id: number | null;
  documento?: string | null;
  del_directorio?: boolean;
  persona: string;
  cargo: string | null;
  tiene_usuario: boolean;
}

/** Habilita a una persona para inspeccionar todos o algunos botiquines, como máximo hasta fin de mes. */
@Component({
  selector: 'app-habilitacion-botiquin-form',
  templateUrl: './habilitacion-form.page.html',
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, CampoMultipleComponent, ListaVaciaComponent, AvisoSinConexionComponent],
})
export class HabilitacionFormPage implements OnInit {
  busqueda = '';
  buscando = false;
  buscado = false;
  personas: PersonaBuscada[] = [];
  directorioNoDisponible = false;
  persona: PersonaBuscada | null = null;
  opciones: OpcionBuscable[] = [];
  todos = true;
  elegidos: number[] = [];
  guardando = false;
  readonly hoy = hoyLima();
  readonly finDeMes: string;
  hasta: string;
  private turno = 0;

  constructor(
    private api: ApiService,
    private nav: NavController,
    private toastCtrl: ToastController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ helpCircleOutline, peopleOutline });
    const [a, m] = this.hoy.split('-').map(Number);
    this.finDeMes = new Date(Date.UTC(a, m, 0)).toISOString().slice(0, 10);
    this.hasta = this.finDeMes;
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-habilitar', this.host.nativeElement, RECORRIDO_HABILITAR);
  }

  async ngOnInit() {
    try {
      const r = await this.api.get<any>('botiquines?solo_activos=1');
      this.opciones = (r?.data ?? []).map((b: Botiquin) => ({ valor: b.id, texto: `${b.codigo} · ${b.descripcion}` }));
    } catch (e: any) {
      this.toast(e?.message || 'No se pudieron cargar los botiquines', 'danger');
    }
  }

  async buscar() {
    const turno = ++this.turno;
    const texto = (this.busqueda ?? '').trim();
    this.buscado = false;
    if (texto.length < 3) {
      this.personas = [];
      this.buscando = false;
      return;
    }
    this.buscando = true;
    try {
      const r = await this.api.get<any>(`botiquin-habilitaciones/personas?buscar=${encodeURIComponent(texto)}`);
      if (turno !== this.turno) return; // ya se escribió otra cosa
      this.personas = r?.data ?? [];
      this.directorioNoDisponible = !!r?.directorio_no_disponible;
      this.buscado = true;
    } catch (e: any) {
      if (turno === this.turno) this.toast(e?.message || 'No se pudo buscar', 'danger');
    } finally {
      if (turno === this.turno) this.buscando = false;
    }
  }

  elegir(p: PersonaBuscada) {
    this.persona = p;
  }

  async guardar() {
    if (!this.persona || this.guardando) return;
    this.guardando = true;
    try {
      const r = await this.api.post<any>('botiquin-habilitaciones', {
        // Quien viene del directorio se identifica por su documento: se registra en Personal al habilitarlo.
        ...(this.persona.id != null ? { personal_id: this.persona.id } : { documento: this.persona.documento }),
        hasta: this.hasta,
        botiquin_ids: this.todos ? [] : this.elegidos,
      });
      this.toast(r?.message || 'Persona habilitada', r?.data?.tiene_usuario === false ? 'warning' : 'success');
      this.nav.navigateBack('/inspeccion-botiquines/habilitaciones');
    } catch (e: any) {
      this.toast(mensajeDeError(e, 'No se pudo habilitar a la persona'), 'danger');
    } finally {
      this.guardando = false;
    }
  }

  private async toast(message: string, color: string) {
    const t = await this.toastCtrl.create({ message, duration: 3500, position: 'bottom', color });
    await t.present();
  }
}

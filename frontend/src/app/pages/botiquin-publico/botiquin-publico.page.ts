import { Component, CUSTOM_ELEMENTS_SCHEMA, OnInit } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { addIcons } from 'ionicons';
import { addOutline, checkmarkCircleOutline, medkitOutline, removeOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { BotiquinAccesoService } from '../../services/botiquin-acceso.service';
import { normalizar } from '../../components/lista-catalogo/filtro-catalogo';
import { mensajeDeError } from '../botiquines/botiquin.model';

interface InsumoUsado {
  id: number;
  nombre: string;
  unidad: string;
  presentacion: string | null;
  cantidad: number;
}

/**
 * Formulario público de uso de botiquín: lo abre el QR pegado en cada uno, sin iniciar sesión.
 * Pasos: DNI → confirmar el nombre → insumos usados y para qué → enviado (queda por validar).
 */
@Component({
  selector: 'app-botiquin-publico',
  templateUrl: './botiquin-publico.page.html',
  styleUrls: ['./botiquin-publico.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule, RouterLink],
})
export class BotiquinPublicoPage implements OnInit {
  paso: 'cargando' | 'error' | 'dni' | 'confirmar' | 'uso' | 'listo' = 'cargando';
  botiquin: { id: number; codigo: string; descripcion: string } | null = null;
  insumos: InsumoUsado[] = [];
  dni = '';
  nombre = '';
  busqueda = '';
  descripcion = '';
  error = '';
  ocupado = false;
  private codigo = '';

  constructor(
    private route: ActivatedRoute,
    private api: ApiService,
    private auth: AuthService,
    private acceso: BotiquinAccesoService,
  ) {
    addIcons({ addOutline, checkmarkCircleOutline, medkitOutline, removeOutline });
  }

  async ngOnInit() {
    this.codigo = this.route.snapshot.paramMap.get('codigo') ?? '';
    if (this.auth.isAuthenticated) void this.acceso.refrescar();
    await this.cargar();
  }

  /** Quien ya inició sesión y puede inspeccionar entra directo a la inspección del mes. */
  get puedeInspeccionar(): boolean {
    return this.auth.isAuthenticated
      && (this.auth.hasPermission('botiquines.inspeccionar') || this.acceso.habilitado);
  }

  async cargar() {
    this.paso = 'cargando';
    try {
      const r = await this.api.get<any>(this.url());
      this.botiquin = r.data;
      this.insumos = (r.data.insumos ?? []).map((i: any) => ({ ...i, cantidad: 0 }));
      this.error = '';
      this.paso = 'dni';
    } catch (e: any) {
      this.error = this.texto(e, 'No se pudo abrir el botiquín. Revisa tu conexión e inténtalo de nuevo.');
      this.paso = 'error';
    }
  }

  get dniValido(): boolean {
    return /^[0-9A-Za-z]{8,12}$/.test(this.dni.trim());
  }

  async buscarPersona() {
    if (!this.dniValido || this.ocupado) return;
    await this.intentar(async () => {
      const r = await this.api.post<any>(this.url('/persona'), { dni: this.dni.trim() });
      this.nombre = r.data.nombre;
      this.paso = 'confirmar';
    }, 'No se pudo comprobar el DNI.');
  }

  noSoyYo() {
    this.dni = '';
    this.nombre = '';
    this.error = '';
    this.paso = 'dni';
  }

  get visibles(): InsumoUsado[] {
    const q = normalizar(this.busqueda);
    return q ? this.insumos.filter((i) => normalizar(i.nombre).includes(q)) : this.insumos;
  }

  get usados(): InsumoUsado[] {
    return this.insumos.filter((i) => i.cantidad > 0);
  }

  cambiar(i: InsumoUsado, delta: number) {
    i.cantidad = Math.min(500, Math.max(0, i.cantidad + delta));
  }

  get completo(): boolean {
    return this.usados.length > 0 && this.descripcion.trim().length >= 5;
  }

  async enviar() {
    if (!this.completo || this.ocupado) return;
    await this.intentar(async () => {
      await this.api.post(this.url('/usos'), {
        dni: this.dni.trim(),
        descripcion: this.descripcion.trim(),
        items: this.usados.map((i) => ({ insumo_id: i.id, cantidad: i.cantidad })),
      });
      this.paso = 'listo';
    }, 'No se pudo registrar el uso. Inténtalo de nuevo.');
  }

  /** Teléfono compartido: borra todo para que otra persona registre. */
  otro() {
    this.insumos.forEach((i) => (i.cantidad = 0));
    this.descripcion = '';
    this.busqueda = '';
    this.noSoyYo();
  }

  private async intentar(accion: () => Promise<void>, porDefecto: string) {
    this.ocupado = true;
    this.error = '';
    try {
      await accion();
    } catch (e: any) {
      this.error = this.texto(e, porDefecto);
    } finally {
      this.ocupado = false;
    }
  }

  private texto(e: any, porDefecto: string): string {
    if (e?.status === 429) return e?.error?.message ?? 'Demasiados intentos. Espera un minuto y vuelve a probar.';
    if (!e?.status) return porDefecto; // sin conexión
    return mensajeDeError(e, porDefecto);
  }

  private url(sufijo = ''): string {
    return `publico/botiquines/${encodeURIComponent(this.codigo)}${sufijo}`;
  }
}

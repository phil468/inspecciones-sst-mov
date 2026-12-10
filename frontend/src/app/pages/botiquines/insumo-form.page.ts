import { Component, ElementRef, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { FormBuilder, FormGroup, Validators, ReactiveFormsModule } from '@angular/forms';
import { Router, ActivatedRoute } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ToastController, LoadingController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { addIcons } from 'ionicons';
import { arrowBackOutline, helpCircleOutline, saveOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { RecorridoService } from '../../services/recorrido.service';
import { BotonEliminarComponent } from '../../components/lista-catalogo/boton-eliminar.component';
import { mensajeDeError, textoMinimo, TIPOS_BOTIQUIN } from './botiquin.model';
import { RECORRIDO_FICHA_INSUMO } from './recorridos';

/**
 * Ficha de un insumo. Cambiar el mínimo afecta a las inspecciones nuevas; las ya registradas
 * guardan el mínimo que tenían. Sin botiquines.update, solo lectura.
 */
@Component({
  selector: 'app-insumo-form',
  templateUrl: './insumo-form.page.html',
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, ReactiveFormsModule, BotonEliminarComponent],
  styles: ['.button-container { padding: 20px; } ion-list { padding: 16px 0 0; }'],
})
export class InsumoFormPage implements OnInit {
  form!: FormGroup;
  id?: number;
  soloLectura = false;
  readonly tipos = TIPOS_BOTIQUIN;
  readonly eliminarRegistro = () => this.api.delete(`botiquin-insumos/${this.id}`);

  constructor(
    private fb: FormBuilder,
    private router: Router,
    private route: ActivatedRoute,
    private api: ApiService,
    private auth: AuthService,
    private toastCtrl: ToastController,
    private loadingCtrl: LoadingController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ arrowBackOutline, helpCircleOutline, saveOutline });
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-insumo', this.host.nativeElement, RECORRIDO_FICHA_INSUMO);
  }

  get esEdicion(): boolean {
    return this.id != null;
  }

  get puedeEliminar(): boolean {
    return this.esEdicion && this.auth.hasPermission('botiquines.delete');
  }

  get vistaPrevia(): string {
    const v = this.form.getRawValue();
    return v.minimo === null || v.minimo === '' ? '' : textoMinimo(v);
  }

  async ngOnInit() {
    const tipo = this.route.snapshot.queryParamMap.get('tipo') === 'portatil' ? 'portatil' : 'fijo';
    this.form = this.fb.group({
      tipo: [tipo, Validators.required],
      nombre: ['', [Validators.required, Validators.maxLength(150)]],
      minimo: [1 as number | null, [Validators.required, Validators.min(0), Validators.max(10000)]],
      unidad: ['und.', [Validators.required, Validators.maxLength(20)]],
      presentacion: ['', Validators.maxLength(100)],
      controla_vencimiento: [true],
      activo: [true],
    });

    const id = this.route.snapshot.paramMap.get('id');
    if (!id) return;
    this.id = Number(id);
    if (!this.auth.hasPermission('botiquines.update')) {
      this.soloLectura = true;
      this.form.disable();
    }
    const cargando = await this.loadingCtrl.create({ message: 'Cargando insumo...' });
    await cargando.present();
    try {
      const r = await this.api.get<any>(`botiquin-insumos/${this.id}`);
      this.form.patchValue(r.data);
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo cargar el insumo', 'danger');
      this.volver();
    } finally {
      await cargando.dismiss();
    }
  }

  async guardar() {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.toast('Completa el nombre, el mínimo y la unidad', 'warning');
      return;
    }
    const cargando = await this.loadingCtrl.create({ message: 'Guardando insumo...' });
    await cargando.present();
    try {
      const v = this.form.getRawValue();
      const datos = { ...v, minimo: Math.trunc(Number(v.minimo)) };
      if (this.esEdicion) await this.api.put(`botiquin-insumos/${this.id}`, datos);
      else await this.api.post('botiquin-insumos', datos);
      this.toast('Insumo guardado', 'success');
      this.volver();
    } catch (e: any) {
      this.toast(mensajeDeError(e, 'No se pudo guardar el insumo'), 'danger');
    } finally {
      await cargando.dismiss();
    }
  }

  volver() {
    this.router.navigate(['/botiquines/insumos']);
  }

  private async toast(message: string, color: string) {
    const t = await this.toastCtrl.create({ message, duration: 3000, position: 'bottom', color });
    await t.present();
  }
}

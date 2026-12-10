import { Component, ElementRef, OnDestroy, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { FormBuilder, FormGroup, Validators, ReactiveFormsModule } from '@angular/forms';
import { Router, ActivatedRoute } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ToastController, LoadingController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { addIcons } from 'ionicons';
import { arrowBackOutline, downloadOutline, helpCircleOutline, printOutline, saveOutline } from 'ionicons/icons';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { RecorridoService } from '../../services/recorrido.service';
import { DescargaArchivoService } from '../../services/descarga-archivo.service';
import { BotonEliminarComponent } from '../../components/lista-catalogo/boton-eliminar.component';
import { Botiquin, mensajeDeError, MESES } from './botiquin.model';
import { RECORRIDO_FICHA_BOTIQUIN } from './recorridos';

/**
 * Ficha de un botiquín. Fijo: sede y ubicación. Portátil: placa, tipo de vehículo y marca.
 * Ya guardado, muestra su QR para descargarlo o imprimirlo. Sin botiquines.update, solo lectura.
 */
@Component({
  selector: 'app-botiquin-form',
  templateUrl: './botiquin-form.page.html',
  styleUrls: ['./botiquin-form.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, ReactiveFormsModule, BotonEliminarComponent],
})
export class BotiquinFormPage implements OnInit, OnDestroy {
  form!: FormGroup;
  id?: number;
  botiquin?: Botiquin;
  soloLectura = false;
  sedes: { id: number; nombre: string }[] = [];
  qrUrl: string | null = null;
  readonly meses = MESES;
  readonly eliminarRegistro = () => this.api.delete(`botiquines/${this.id}`);

  constructor(
    private fb: FormBuilder,
    private router: Router,
    private route: ActivatedRoute,
    private api: ApiService,
    private auth: AuthService,
    private descargas: DescargaArchivoService,
    private toastCtrl: ToastController,
    private loadingCtrl: LoadingController,
    private recorrido: RecorridoService,
    private host: ElementRef<HTMLElement>,
  ) {
    addIcons({ arrowBackOutline, downloadOutline, helpCircleOutline, printOutline, saveOutline });
  }

  ayuda() {
    this.recorrido.iniciar('botiquines-ficha', this.host.nativeElement, RECORRIDO_FICHA_BOTIQUIN);
  }

  get esEdicion(): boolean {
    return this.id != null;
  }

  get esPortatil(): boolean {
    return this.form.get('tipo')?.value === 'portatil';
  }

  get puedeEliminar(): boolean {
    return this.esEdicion && this.auth.hasPermission('botiquines.delete');
  }

  async ngOnInit() {
    this.form = this.fb.group({
      codigo: ['', [Validators.required, Validators.maxLength(30)]],
      tipo: ['fijo', Validators.required],
      fundo_id: [null as number | null],
      ubicacion: ['', Validators.maxLength(150)],
      placa: ['', Validators.maxLength(20)],
      tipo_vehiculo: ['', Validators.maxLength(60)],
      marca: ['', Validators.maxLength(60)],
      observaciones: ['', Validators.maxLength(500)],
      activo: [true],
    });
    this.form.get('tipo')!.valueChanges.subscribe(() => this.ajustarValidadores());
    this.ajustarValidadores();

    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.id = Number(id);
      if (!this.auth.hasPermission('botiquines.update')) {
        this.soloLectura = true;
        this.form.disable();
      }
    }
    await this.cargarSedes();
    if (this.esEdicion) await this.cargar();
  }

  ngOnDestroy() {
    if (this.qrUrl) URL.revokeObjectURL(this.qrUrl);
  }

  /** Fijo exige sede; portátil exige placa (igual que la API). */
  private ajustarValidadores() {
    const sede = this.form.get('fundo_id')!;
    const placa = this.form.get('placa')!;
    if (this.esPortatil) {
      sede.clearValidators();
      placa.setValidators([Validators.required, Validators.maxLength(20)]);
    } else {
      sede.setValidators(Validators.required);
      placa.setValidators(Validators.maxLength(20));
    }
    sede.updateValueAndValidity({ emitEvent: false });
    placa.updateValueAndValidity({ emitEvent: false });
  }

  private async cargarSedes() {
    try {
      const r = await this.api.get<any>('fundos');
      this.sedes = (r?.data ?? []).map((f: any) => ({ id: f.id, nombre: f.nombre }));
    } catch {
      this.sedes = [];
    }
  }

  private async cargar() {
    const cargando = await this.loadingCtrl.create({ message: 'Cargando botiquín...' });
    await cargando.present();
    try {
      const r = await this.api.get<any>(`botiquines/${this.id}`);
      this.botiquin = r.data as Botiquin;
      // Una sede ya inactiva no viene en la lista: se agrega para no perderla al guardar.
      if (this.botiquin.fundo_id && !this.sedes.some((s) => s.id === this.botiquin!.fundo_id)) {
        this.sedes.push({ id: this.botiquin.fundo_id, nombre: this.botiquin.sede ?? 'Sede inactiva' });
      }
      this.form.patchValue(this.botiquin);
      this.cargarQr();
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo cargar el botiquín', 'danger');
      this.volver();
    } finally {
      await cargando.dismiss();
    }
  }

  private async cargarQr() {
    try {
      const { blob } = await this.descargas.obtener(`botiquines/${this.id}/qr`);
      if (this.qrUrl) URL.revokeObjectURL(this.qrUrl);
      this.qrUrl = URL.createObjectURL(blob);
    } catch {
      this.qrUrl = null;
    }
  }

  async guardar() {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.toast(this.esPortatil ? 'Completa el código y la placa' : 'Completa el código y la sede', 'warning');
      return;
    }
    const cargando = await this.loadingCtrl.create({ message: 'Guardando botiquín...' });
    await cargando.present();
    try {
      const v = this.form.getRawValue();
      const datos = this.esPortatil
        ? { ...v, fundo_id: null, ubicacion: null }
        : { ...v, placa: null, tipo_vehiculo: null, marca: null };
      if (this.esEdicion) await this.api.put(`botiquines/${this.id}`, datos);
      else await this.api.post('botiquines', datos);
      this.toast('Botiquín guardado', 'success');
      this.volver();
    } catch (e: any) {
      this.toast(mensajeDeError(e, 'No se pudo guardar el botiquín'), 'danger');
    } finally {
      await cargando.dismiss();
    }
  }

  async descargarQr() {
    try {
      await this.descargas.descargar(`botiquines/${this.id}/qr`, `QR-${this.botiquin?.codigo}.png`, 'Enviar o imprimir el QR');
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo descargar el QR', 'danger');
    }
  }

  async hojaImprimible() {
    try {
      await this.descargas.descargar(`botiquines/qr-imprimible?ids=${this.id}`, `QR-${this.botiquin?.codigo}.xlsx`,
        'Imprimir o enviar la etiqueta');
    } catch (e: any) {
      this.toast(e?.message || 'No se pudo generar la etiqueta', 'danger');
    }
  }

  volver() {
    this.router.navigate(['/botiquines']);
  }

  private async toast(message: string, color: string) {
    const t = await this.toastCtrl.create({ message, duration: 3000, position: 'bottom', color });
    await t.present();
  }
}

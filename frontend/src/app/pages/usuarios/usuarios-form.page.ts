import { Component, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { CommonModule } from '@angular/common';
import {
  AbstractControl,
  FormBuilder,
  FormGroup,
  ValidationErrors,
  Validators,
  ReactiveFormsModule,
} from '@angular/forms';
import { IonicModule } from '@ionic/angular';
import { AlertController } from '@ionic/angular/standalone';
import { Router, ActivatedRoute } from '@angular/router';
import { UsuarioService } from '../../services/usuario.service';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { DatabaseService } from '../../services/database.service';
import { Rol } from '../../models/usuario.model';
import { CampoBuscableComponent, OpcionBuscable } from '../../components/campo-buscable/campo-buscable.component';
import { completarCorreo, DOMINIO_CORPORATIVO, esCorporativo } from '../../services/correo-persona.service';

/**
 * Crear o editar un usuario. Reglas:
 * - El usuario se vincula a su ficha de personal y toma de ella su nombre.
 * - Correo @movitecnica.com.pe: entra con Microsoft (sin contraseña). Otro dominio (solo
 *   administradores y supervisores): contraseña temporal que debe cambiar al entrar.
 * - Solo un administrador cambia el correo de un usuario existente.
 */
@Component({
  selector: 'app-usuarios-form',
  templateUrl: './usuarios-form.page.html',
  styleUrls: ['./usuarios-form.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [CommonModule, ReactiveFormsModule, IonicModule, CampoBuscableComponent],
})
export class UsuariosFormPage implements OnInit {
  usuarioForm!: FormGroup;
  isEditMode = false;
  usuarioId: number | null = null;
  roles: Rol[] = [];
  isLoading = false;
  readonly dominio = DOMINIO_CORPORATIVO;
  opcionesPersonal: OpcionBuscable[] = [];
  private nombresPersonal = new Map<number, string>();
  textoPersonalActual = '';
  emailAnterior: string | null = null;
  debeCambiarClave = false;
  private personalOriginal: number | null = null;

  constructor(
    private fb: FormBuilder,
    private usuarioService: UsuarioService,
    private api: ApiService,
    private auth: AuthService,
    private db: DatabaseService,
    private router: Router,
    private route: ActivatedRoute,
    private alertController: AlertController,
  ) {}

  get esAdmin(): boolean {
    return this.auth.isAdmin();
  }

  get puedeOtrosDominios(): boolean {
    return this.auth.isAdmin() || this.auth.isSupervisor();
  }

  get esCorporativoActual(): boolean {
    return esCorporativo(this.usuarioForm?.get('email')?.value);
  }

  get errorEmail(): string {
    const c = this.usuarioForm.get('email');
    if (c?.hasError('dominio')) return `Solo se aceptan correos @${DOMINIO_CORPORATIVO}`;
    return 'Correo inválido';
  }

  ngOnInit() {
    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.isEditMode = true;
      this.usuarioId = parseInt(id, 10);
    }
    this.initForm();
    this.loadRoles();
    void this.cargarPersonal();
    if (this.isEditMode && this.usuarioId) this.loadUsuario(this.usuarioId);
  }

  initForm() {
    const dominio = (c: AbstractControl): ValidationErrors | null =>
      !c.value || esCorporativo(c.value) || this.puedeOtrosDominios ? null : { dominio: true };
    this.usuarioForm = this.fb.group({
      personal_id: [null as number | null],
      name: ['', [Validators.required, Validators.minLength(3)]],
      email: ['', [Validators.required, Validators.email, dominio]],
      password: ['', [Validators.minLength(6)]],
      activo: [1],
      role_id: ['', Validators.required],
    });
    if (this.isEditMode && !this.esAdmin) this.usuarioForm.get('email')?.disable();
  }

  /** Personal del catálogo del teléfono (funciona sin conexión). */
  private async cargarPersonal(): Promise<void> {
    const lista: any[] = await this.db.personal.toArray();
    this.opcionesPersonal = lista
      .filter((p) => !p.cesado || p.id === this.personalOriginal)
      .map((p) => {
        const nombre = p.name || [p.nombres, p.apellido_paterno, p.apellido_materno].filter((x: string) => x).join(' ');
        this.nombresPersonal.set(p.id, nombre);
        return { valor: p.id, texto: p.dni ? `${nombre} · DNI ${p.dni}` : nombre };
      });
  }

  completarEmail(): void {
    const c = this.usuarioForm.get('email');
    if (c && c.enabled && c.value && !String(c.value).includes('@')) c.setValue(completarCorreo(c.value));
  }

  async alCambiarPersonal(id: number | null): Promise<void> {
    if (this.isEditMode && this.personalOriginal && id !== this.personalOriginal) {
      const a = await this.alertController.create({
        header: 'Cambiar personal vinculado',
        message: 'El usuario pasará a ser de otra persona: tomará su nombre y deberá registrar su propia firma. El cambio queda registrado.',
        buttons: [
          { text: 'Cancelar', role: 'cancel' },
          { text: 'Cambiar', role: 'confirm' },
        ],
      });
      await a.present();
      if ((await a.onDidDismiss()).role !== 'confirm') {
        this.usuarioForm.patchValue({ personal_id: this.personalOriginal });
        return;
      }
    }
    if (id) {
      const nombre = this.nombresPersonal.get(id);
      if (nombre) this.usuarioForm.patchValue({ name: nombre });
    }
  }

  loadRoles() {
    this.usuarioService
      .getRoles()
      .then((response: any) => (this.roles = response.data || response))
      .catch((error) => console.error('Error cargando roles:', error));
  }

  loadUsuario(id: number) {
    this.isLoading = true;
    this.usuarioService
      .getUsuario(id)
      .then((response: any) => {
        const usuario = response.data || response;
        this.personalOriginal = usuario.personal_id ?? null;
        this.textoPersonalActual = usuario.personal?.name ?? (usuario.personal_id ? `Personal #${usuario.personal_id}` : '');
        this.emailAnterior = usuario.email_anterior ?? null;
        this.debeCambiarClave = !!usuario.debe_cambiar_clave;
        this.usuarioForm.patchValue({
          personal_id: usuario.personal_id ?? null,
          name: usuario.name,
          email: usuario.email,
          activo: usuario.activo,
          role_id: usuario.roles && usuario.roles.length > 0 ? usuario.roles[0].id : '',
        });
        void this.cargarPersonal();
        this.isLoading = false;
      })
      .catch((error) => {
        console.error('Error cargando usuario:', error);
        this.showAlert('Error al cargar usuario');
        this.isLoading = false;
      });
  }

  async guardar() {
    this.completarEmail();
    if (this.usuarioForm.invalid) {
      this.usuarioForm.markAllAsTouched();
      return;
    }

    this.isLoading = true;
    const formData: any = { ...this.usuarioForm.getRawValue() };
    if (this.isEditMode && !this.esAdmin) delete formData.email;
    if (!formData.password || formData.password.trim() === '' || this.esCorporativoActual) delete formData.password;
    if (this.isEditMode && formData.personal_id === this.personalOriginal) delete formData.personal_id;

    const request = this.isEditMode
      ? this.usuarioService.updateUsuario(this.usuarioId!, formData)
      : this.usuarioService.createUsuario(formData);

    request
      .then((r: any) => {
        this.showAlert(r?.message || (this.isEditMode ? 'Usuario actualizado correctamente' : 'Usuario creado correctamente'));
        this.router.navigate(['/usuarios']);
        this.isLoading = false;
      })
      .catch((error: any) => {
        console.error('Error guardando usuario:', error);
        const errores = error?.error?.errors;
        const detalle = errores ? ([] as string[]).concat(...(Object.values(errores) as string[][])).join(" ") : error?.error?.message || error?.message;
        this.showAlert(detalle || 'Error al guardar usuario');
        this.isLoading = false;
      });
  }

  async enviarClaveTemporal(): Promise<void> {
    if (!this.usuarioId) return;
    this.isLoading = true;
    try {
      const r: any = await this.api.post(`/usuarios/${this.usuarioId}/clave-temporal`, {});
      this.debeCambiarClave = true;
      await this.showAlert(r?.message || 'Contraseña temporal enviada');
    } catch (e: any) {
      await this.showAlert(e?.error?.message || e?.message || 'No se pudo enviar la contraseña temporal');
    } finally {
      this.isLoading = false;
    }
  }

  async showAlert(message: string) {
    const alert = await this.alertController.create({ header: 'Información', message, buttons: ['OK'] });
    await alert.present();
  }

  volver() {
    this.router.navigate(['/usuarios']);
  }
}

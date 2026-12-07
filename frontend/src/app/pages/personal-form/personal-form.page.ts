import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import {
  FormBuilder,
  FormControl,
  FormGroup,
  Validators,
  ReactiveFormsModule,
} from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  IonContent,
  IonHeader,
  IonTitle,
  IonToolbar,
  IonButtons,
  IonBackButton,
  IonButton,
  IonList,
  IonItem,
  IonLabel,
  IonInput,
  IonSelect,
  IonSelectOption,
  IonToggle,
  IonBadge,
  IonCard,
  IonCardHeader,
  IonCardTitle,
  IonCardContent,
  IonIcon,
  IonListHeader,
  AlertController,
  ToastController,
  LoadingController,
  ModalController,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import {
  save,
  close,
  personOutline,
  briefcaseOutline,
  businessOutline,
  calendarOutline,
  mailOutline,
  callOutline,
  locationOutline,
  checkmarkCircle,
  closeCircle,
  shieldCheckmarkOutline,
  swapHorizontalOutline,
} from 'ionicons/icons';
import {
  Personal,
  Empresa,
  Area,
  Cargo,
  TipoDeTrabajador,
  TipoDePersonal,
  Planilla,
} from '../../models/catalogo.model';
import { ApiService } from '../../services/api.service';
import { StorageService } from '../../services/storage.service';
import {
  AccesoPersonal,
  AccesoPersonalService,
  COLOR_ACCESO,
  ETIQUETA_ACCESO,
  PendientesPersona,
} from '../../services/acceso-personal.service';
import { CampoBuscableComponent, OpcionBuscable } from '../../components/campo-buscable/campo-buscable.component';
import { SupervisorModalComponent } from './supervisor-modal/supervisor-modal.component';
import { BuscadorDirectorioComponent } from '../../components/buscador-directorio/buscador-directorio.component';
import {
  CatalogosDelDirectorio,
  DirectorioService,
  normalizarBusqueda,
  PersonaDirectorio,
} from '../../services/directorio.service';

@Component({
  selector: 'app-personal-form',
  templateUrl: './personal-form.page.html',
  styleUrls: ['./personal-form.page.scss'],
  standalone: true,
  imports: [
    CommonModule,
    ReactiveFormsModule,
    IonContent,
    IonHeader,
    IonTitle,
    IonToolbar,
    IonButtons,
    IonBackButton,
    IonButton,
    IonList,
    IonItem,
    IonLabel,
    IonInput,
    IonSelect,
    IonSelectOption,
    IonToggle,
    IonBadge,
    IonCard,
    IonCardHeader,
    IonCardTitle,
    IonCardContent,
    IonIcon,
    IonListHeader,
    BuscadorDirectorioComponent,
    CampoBuscableComponent,
  ],
})
export class PersonalFormPage implements OnInit {
  personalForm!: FormGroup;
  personalId: number | null = null;
  personal: Personal | null = null;
  isEditMode: boolean = false;
  isViewMode: boolean = false;

  // Catálogos
  empresas: Empresa[] = [];
  areas: Area[] = [];
  cargos: Cargo[] = [];
  tiposDeTrabajador: TipoDeTrabajador[] = [];
  tiposDePersonal: TipoDePersonal[] = [];
  planillas: Planilla[] = [];
  personalList: Personal[] = []; // Para reporta_a

  loading: boolean = false;
  intentoGuardar = false;
  /** Evita enviar el alta dos veces si se pulsa "Guardar" seguido. */
  guardando = false;

  /** Acceso al sistema de la persona (null sin conexión o en el alta). */
  acceso: AccesoPersonal | null = null;
  enviandoAcceso = false;
  readonly etiquetaAcceso = ETIQUETA_ACCESO;
  readonly colorAcceso = COLOR_ACCESO;
  get puedeGestionarAcceso(): boolean {
    return this.accesoPersonal.puedeGestionar();
  }
  get puedeVerUsuarios(): boolean {
    return this.accesoPersonal.puedeVerUsuarios();
  }

  /** Hallazgos abiertos de una persona cesada, para pasarlos a quien la reemplaza. */
  pendientes: PendientesPersona | null = null;
  readonly destinoPendientes = new FormControl<number | null>(null);
  opcionesDestino: OpcionBuscable[] = [];
  traspasando = false;

  private etiquetas: Record<string, string> = {
    dni: 'DNI o documento (6 a 15 letras, números o guiones)',
    nombres: 'Nombres',
    apellido_paterno: 'Apellido paterno',
    empresa_id: 'Empresa',
    cargo_id: 'Cargo',
    email: 'Correo (obligatorio y válido si es inspector)',
  };

  constructor(
    private fb: FormBuilder,
    private route: ActivatedRoute,
    private router: Router,
    private apiService: ApiService,
    private storageService: StorageService,
    private alertController: AlertController,
    private toastController: ToastController,
    private loadingController: LoadingController,
    private modalController: ModalController,
    private directorioService: DirectorioService,
    private accesoPersonal: AccesoPersonalService,
  ) {
    addIcons({
      save,
      close,
      personOutline,
      briefcaseOutline,
      businessOutline,
      calendarOutline,
      mailOutline,
      callOutline,
      locationOutline,
      checkmarkCircle,
      closeCircle,
      shieldCheckmarkOutline,
      swapHorizontalOutline,
    });
  }

  ngOnInit() {
    this.initForm();
    this.loadCatalogos();
    this.checkMode();
  }

  /**
   * Inicializar formulario
   */
  initForm() {
    this.personalForm = this.fb.group({
      // DNI (8 dígitos), carné de extranjería u otro documento; el servidor admite hasta 100.
      dni: ['', [Validators.required, Validators.pattern(/^[A-Za-z0-9-]{6,15}$/)]],
      nombres: ['', Validators.required],
      apellido_paterno: ['', Validators.required],
      apellido_materno: [''],
      empresa_id: [null, Validators.required],
      area_id: [null],
      cargo_id: [null, Validators.required],
      tipo_de_trabajador_id: [null],
      tipo_de_personal_id: [null],
      planilla_id: [null],
      reporta_a: [null],
      email: ['', Validators.email],
      telefono: [''],
      fecha_ingreso: [''],
      fecha_cese: [''],
      cesado: [false],
      seleccionado: [false],
      importado: [false],
      inspector: [false], // Campo para indicar si es inspector
    });

    // Si marca como inspector, hacer obligatorio el email
    this.personalForm
      .get('inspector')
      ?.valueChanges.subscribe((isInspector) => {
        const emailControl = this.personalForm.get('email');
        if (isInspector) {
          emailControl?.setValidators([Validators.required, Validators.email]);
        } else {
          emailControl?.setValidators([Validators.email]);
        }
        emailControl?.updateValueAndValidity();
      });
  }

  /**
   * Verificar modo (nuevo, editar, ver)
   */
  checkMode() {
    const id = this.route.snapshot.paramMap.get('id');
    const detalleId = this.route.snapshot.paramMap.get('detalleId');

    console.log('checkMode - id:', id, 'detalleId:', detalleId);

    if (id === 'nuevo') {
      this.isEditMode = false;
      this.isViewMode = false;
    } else if (detalleId) {
      // Ruta: /personal/detalle/:detalleId (solo lectura)
      this.personalId = Number(detalleId);
      this.isViewMode = true;
      this.isEditMode = false;
      console.log('Modo Ver - Personal ID:', this.personalId);
      this.loadPersonal();
    } else if (id && id !== 'nuevo') {
      // Ruta: /personal/editar/:id (edición)
      this.personalId = Number(id);
      this.isEditMode = true;
      this.isViewMode = false;
      console.log('Modo Editar - Personal ID:', this.personalId);
      this.loadPersonal();
    }
  }

  /**
   * Cargar catálogos
   */
  async loadCatalogos() {
    try {
      const catalogos = await this.storageService.getCatalogos();
      if (catalogos) {
        this.empresas = catalogos.empresas || [];
        this.areas = catalogos.areas || [];
        this.cargos = catalogos.cargos || [];
        this.tiposDeTrabajador = catalogos.tipos_trabajador || [];
        this.tiposDePersonal = catalogos.tipos_personal || [];
        this.planillas = catalogos.planillas || [];
      }
      this.empresaPorDefecto();

      // Cargar personal para reporta_a (ordenado alfabéticamente)
      const personal = await this.storageService.getActivePersonal();
      this.personalList = personal.sort((a, b) =>
        (a.name || '').localeCompare(b.name || '', 'es', {
          sensitivity: 'base',
        }),
      );
    } catch (error) {
      console.error('Error cargando catálogos:', error);
    }
  }

  /**
   * Llena el formulario con la persona elegida en el directorio de la empresa. Cargo y área se
   * proponen solo si el nombre coincide con uno del catálogo; empresa y lo demás se revisan a mano.
   */
  async usarDelDirectorio(persona: PersonaDirectorio) {
    this.empresaPorDefecto();
    this.personalForm.patchValue({
      dni: persona.documento,
      apellido_paterno: persona.apellido_paterno ?? '',
      apellido_materno: persona.apellido_materno ?? '',
      nombres: persona.nombres ?? '',
      email: persona.correo ?? this.personalForm.value.email,
      // No dejar el cargo y el área de la persona elegida antes.
      cargo_id: null,
      area_id: null,
    });

    const existente = (await this.storageService.getAllPersonal()).find(
      (p) => normalizarBusqueda(p.dni).replace(/^0+/, '') === normalizarBusqueda(persona.documento).replace(/^0+/, ''),
    );
    if (existente) {
      this.showToast(`${existente.name} ya está registrado con ese documento.`, 'warning');
      return;
    }

    const avisos = await this.catalogosDelDirectorio(persona);
    const faltan = [
      !this.personalForm.value.empresa_id ? 'empresa' : '',
      !this.personalForm.value.cargo_id ? 'cargo' : '',
      !this.personalForm.value.area_id ? 'área' : '',
    ].filter(Boolean);
    const texto = [
      'Datos cargados del directorio.',
      ...avisos,
      faltan.length ? `Revisa: ${faltan.join(', ')}.` : '',
    ].filter(Boolean).join(' ');
    this.showToast(texto, faltan.length || avisos.length ? 'warning' : 'success');
  }

  /** Con una sola empresa en el catálogo, se elige sola (solo en un alta nueva). */
  private empresaPorDefecto(): void {
    if (this.isEditMode || this.isViewMode) return;
    const activas = this.empresas.filter((e: any) => e.activo !== false);
    if (activas.length === 1 && !this.personalForm.value.empresa_id) {
      this.personalForm.patchValue({ empresa_id: activas[0].id });
    }
  }

  /**
   * Busca en el servidor la sede, el cargo (puesto) y el área de la persona. Si alguno no existe,
   * pregunta si se crea; lo creado se agrega a los catálogos del dispositivo y se selecciona.
   * La sede solo se crea en el catálogo (el personal no tiene sede). Sin conexión, solo se proponen
   * los que ya están en el dispositivo. Devuelve avisos para el mensaje final.
   */
  private async catalogosDelDirectorio(persona: PersonaDirectorio): Promise<string[]> {
    const pedido = {
      empresa_id: this.personalForm.value.empresa_id ?? null,
      sede: persona.sede,
      puesto: persona.puesto,
      area: persona.area,
    };
    let datos: CatalogosDelDirectorio;
    try {
      datos = await this.directorioService.catalogos({ ...pedido, crear: false });
    } catch {
      // Sin conexión o sin permiso: como antes, solo lo que coincide con el catálogo del dispositivo.
      const mismoNombre = (a?: string | null, b?: string | null) =>
        !!a && !!b && normalizarBusqueda(a) === normalizarBusqueda(b);
      const cargo = this.cargos.find((c) => mismoNombre(c.name, persona.puesto));
      const area = this.areas.find((a) => mismoNombre(a.name, persona.area));
      this.personalForm.patchValue({
        ...(cargo ? { cargo_id: cargo.id } : {}),
        ...(area ? { area_id: area.id } : {}),
      });
      return [];
    }

    const etiquetas = { sede: 'Sede', cargo: 'Cargo', area: 'Área' } as const;
    const claves = ['sede', 'cargo', 'area'] as const;
    const porCrear = claves.filter((k) => datos[k]?.estado === 'falta' || datos[k]?.estado === 'inactivo');
    if (porCrear.length > 0) {
      const elegidos = await this.elegirParaCrear(
        porCrear.map((k) => ({
          clave: k,
          texto: `${etiquetas[k]}: ${datos[k]!.nombre}${datos[k]!.estado === 'inactivo' ? ' (desactivado, se reactiva)' : ''}`,
        })),
      );
      if (elegidos.length > 0) {
        // Solo se mandan los elegidos y los que ya existen; los no marcados quedan fuera.
        const incluir = (k: (typeof claves)[number], valor: string | null) =>
          porCrear.includes(k) && !elegidos.includes(k) ? null : valor;
        try {
          datos = await this.directorioService.catalogos({
            ...pedido,
            sede: incluir('sede', pedido.sede),
            puesto: incluir('cargo', pedido.puesto),
            area: incluir('area', pedido.area),
            crear: true,
          });
        } catch {
          this.showToast('No se pudieron crear los datos. Selecciónalos a mano.', 'danger');
        }
      }
    }

    const avisos: string[] = [];
    const tablas = { sede: 'fundos', cargo: 'cargos', area: 'areas' } as const;
    for (const k of claves) {
      const dato = datos[k];
      if (!dato) continue;
      if (dato.item && dato.id != null) {
        await this.storageService.guardarEnCatalogo(tablas[k], dato.item);
        if (k === 'cargo') this.agregarSiFalta(this.cargos, dato.item);
        if (k === 'area') this.agregarSiFalta(this.areas, dato.item);
      }
      if (dato.estado === 'creado' || dato.estado === 'reactivado') {
        const final = k === 'cargo' ? 'o' : 'a'; // el cargo; la sede, el área (femenino)
        avisos.push(`${etiquetas[k]} "${dato.nombre}" ${dato.estado === 'creado' ? 'cread' : 'reactivad'}${final}.`);
      }
      if (dato.estado === 'sin_permiso') {
        const plural = { sede: 'sedes', cargo: 'cargos', area: 'áreas' }[k];
        avisos.push(`No tienes permiso para crear ${plural} ("${dato.nombre}"); pídeselo a un administrador.`);
      }
      if (dato.estado === 'sin_empresa') avisos.push(`Elige la empresa para crear el área "${dato.nombre}".`);
    }
    this.personalForm.patchValue({
      ...(datos.cargo?.item && datos.cargo.id != null ? { cargo_id: datos.cargo.id } : {}),
      ...(datos.area?.item && datos.area.id != null ? { area_id: datos.area.id } : {}),
    });
    return avisos;
  }

  private agregarSiFalta<T extends { id: number }>(lista: T[], item: T): void {
    const i = lista.findIndex((x) => x.id === item.id);
    if (i >= 0) lista[i] = item;
    else lista.push(item);
  }

  /**
   * Lista con casillas (todas marcadas) de lo que falta en los catálogos; devuelve las marcadas.
   * Sin HTML en el mensaje: Ionic lo muestra como texto, y los nombres vienen de otra base.
   */
  private async elegirParaCrear<K extends string>(opciones: { clave: K; texto: string }[]): Promise<K[]> {
    const alerta = await this.alertController.create({
      header: 'Crear datos que faltan',
      subHeader: 'Estos datos del directorio no existen en la app. Marca los que quieras crear:',
      cssClass: 'alerta-crear-catalogos',
      inputs: opciones.map((o) => ({ type: 'checkbox' as const, label: o.texto, value: o.clave, checked: true })),
      buttons: [
        { text: 'Ahora no', role: 'cancel' },
        { text: 'Crear', role: 'confirm' },
      ],
    });
    await alerta.present();
    const { role, data } = await alerta.onDidDismiss<{ values: K[] }>();
    return role === 'confirm' ? (data?.values ?? []) : [];
  }

  /**
   * Cargar personal existente
   */
  async loadPersonal() {
    if (!this.personalId) return;
    void this.cargarAcceso();

    try {
      this.loading = true;
      console.log('loadPersonal - Buscando ID:', this.personalId);

      // Intentar cargar desde IndexedDB primero
      const personalLocal = await this.storageService.getPersonalById(
        this.personalId,
      );

      console.log('Personal desde IndexedDB:', personalLocal);

      if (personalLocal) {
        this.personal = personalLocal;
        console.log('Datos cargados desde IndexedDB:', this.personal);
        this.patchFormValues();

        if (this.isViewMode) {
          this.personalForm.disable();
        }
      } else {
        // Si no está en IndexedDB, intentar desde API
        console.log('No encontrado en IndexedDB, intentando API...');
        try {
          const response = await this.apiService.getPersonalById(
            this.personalId,
          );

          if (response.data) {
            this.personal = response.data;
            console.log('Datos cargados desde API:', this.personal);
            this.patchFormValues();

            if (this.isViewMode) {
              this.personalForm.disable();
            }
          }
        } catch (apiError) {
          console.error('Error cargando desde API:', apiError);
          this.showToast(
            'No se pudo cargar el personal. Verifica tu conexión.',
            'danger',
          );
        }
      }
    } catch (error) {
      console.error('Error cargando personal:', error);
      this.showToast('Error al cargar datos del personal', 'danger');
    } finally {
      this.loading = false;
    }
    void this.cargarPendientes(); // necesita saber si está cesado
  }

  /**
   * Llenar formulario con datos existentes
   */
  patchFormValues() {
    if (!this.personal) return;

    console.log('patchFormValues - Llenando formulario con:', this.personal);

    // Convertir fechas al formato yyyy-MM-dd si es necesario
    const formatDate = (
      dateString: string | null | undefined,
    ): string | null => {
      if (!dateString) return null;
      // Si ya está en formato yyyy-MM-dd, devolverlo tal cual
      if (/^\d{4}-\d{2}-\d{2}$/.test(dateString)) {
        return dateString;
      }
      // Si tiene timestamp, extraer solo la fecha
      return dateString.split('T')[0];
    };

    // Usar los campos individuales si existen, de lo contrario extraer del nombre completo
    let nombres = this.personal.nombres || '';
    let apellido_paterno = this.personal.apellido_paterno || '';
    let apellido_materno = this.personal.apellido_materno || '';

    // Si los campos individuales están vacíos pero hay un nombre completo, extraerlos
    if (!nombres && !apellido_paterno && this.personal.name) {
      const nameParts = this.extractNameParts(this.personal.name);
      nombres = nameParts.nombres;
      apellido_paterno = nameParts.apellido_paterno;
      apellido_materno = nameParts.apellido_materno;
    }

    this.personalForm.patchValue({
      dni: this.personal.dni,
      nombres: nombres,
      apellido_paterno: apellido_paterno,
      apellido_materno: apellido_materno,
      empresa_id: this.personal.empresa_id,
      area_id: this.personal.area_id,
      cargo_id: this.personal.cargo_id,
      tipo_de_trabajador_id: this.personal.tipo_de_trabajador_id,
      tipo_de_personal_id: this.personal.tipo_de_personal_id,
      planilla_id: this.personal.planilla_id,
      reporta_a: this.personal.reporta_a,
      email: this.personal.correo_empresa,
      telefono: this.personal.celular_empresa,
      fecha_ingreso: formatDate(this.personal.fecha_ingreso),
      fecha_cese: formatDate(this.personal.fecha_cese),
      cesado: this.personal.cesado,
      seleccionado: this.personal.seleccionado,
      importado: this.personal.importado,
      inspector: !!this.personal.inspector,
    });

    console.log('Formulario después de patchValue:', this.personalForm.value);
  }

  /**
   * Extraer partes del nombre completo
   */
  extractNameParts(fullName: string): {
    apellido_paterno: string;
    apellido_materno: string;
    nombres: string;
  } {
    const parts = fullName.trim().split(/\s+/);
    if (parts.length === 0) {
      return { apellido_paterno: '', apellido_materno: '', nombres: '' };
    } else if (parts.length === 1) {
      return { apellido_paterno: parts[0], apellido_materno: '', nombres: '' };
    } else if (parts.length === 2) {
      return {
        apellido_paterno: parts[0],
        apellido_materno: parts[1],
        nombres: '',
      };
    } else {
      // Asumimos que los dos primeros son apellidos y el resto son nombres
      return {
        apellido_paterno: parts[0],
        apellido_materno: parts[1],
        nombres: parts.slice(2).join(' '),
      };
    }
  }

  /**
   * Abrir modal para seleccionar supervisor
   */
  async openSupervisorModal() {
    if (this.isViewMode) return;

    const modal = await this.modalController.create({
      component: SupervisorModalComponent,
      componentProps: {
        personalList: this.personalList,
      },
    });

    await modal.present();

    const { data } = await modal.onWillDismiss();
    if (data && data.selected) {
      this.personalForm.patchValue({
        reporta_a: data.selected.id,
      });
      this.showToast(
        `Supervisor seleccionado: ${data.selected.name}`,
        'success',
      );
    }
  }

  /**
   * Obtener nombre del supervisor seleccionado
   */
  getSupervisorNombre(): string {
    const reportaId = this.personalForm.get('reporta_a')?.value;
    if (!reportaId) return 'Seleccione supervisor';
    const supervisor = this.personalList.find((p) => p.id === reportaId);
    return supervisor ? supervisor.name : 'Seleccione supervisor';
  }

  /**
   * Marcar como cesado
   */
  async marcarCesado() {
    if (!this.personalId) return;

    const alert = await this.alertController.create({
      header: 'Confirmar',
      message: '¿Está seguro de marcar este personal como cesado?',
      buttons: [
        {
          text: 'Cancelar',
          role: 'cancel',
        },
        {
          text: 'Confirmar',
          handler: async () => {
            const loading = await this.loadingController.create({
              message: 'Marcando como cesado...',
            });
            await loading.present();

            try {
              await this.apiService.marcarCesado(this.personalId!);
              this.showToast('Personal marcado como cesado', 'success');
              this.router.navigate(['/personal']);
            } catch (error) {
              console.error('Error:', error);
              this.showToast('Error al marcar como cesado', 'danger');
            } finally {
              await loading.dismiss();
            }
          },
        },
      ],
    });

    await alert.present();
  }

  /**
   * Reactivar personal cesado
   */
  async reactivarPersonal() {
    if (!this.personalId) return;

    const alert = await this.alertController.create({
      header: 'Confirmar',
      message: '¿Está seguro de reactivar este personal?',
      buttons: [
        {
          text: 'Cancelar',
          role: 'cancel',
        },
        {
          text: 'Confirmar',
          handler: async () => {
            const loading = await this.loadingController.create({
              message: 'Reactivando personal...',
            });
            await loading.present();

            try {
              await this.apiService.reactivarPersonal(this.personalId!);
              this.showToast('Personal reactivado', 'success');
              this.router.navigate(['/personal']);
            } catch (error) {
              console.error('Error:', error);
              this.showToast('Error al reactivar personal', 'danger');
            } finally {
              await loading.dismiss();
            }
          },
        },
      ],
    });

    await alert.present();
  }

  /**
   * Guardar personal
   */
  private async cargarAcceso() {
    if (!this.personalId) return;
    this.acceso = await this.accesoPersonal.estado(this.personalId);
  }

  /** Solo de personas cesadas: sus hallazgos abiertos se pueden pasar a quien las reemplaza. */
  private async cargarPendientes() {
    this.pendientes = null;
    if (!this.personalId || !this.personal?.cesado || !this.accesoPersonal.puedeTraspasar()) return;
    const p = await this.accesoPersonal.pendientes(this.personalId);
    this.pendientes = p && p.hallazgos_abiertos > 0 ? p : null;
    if (!this.pendientes) return;
    const vigentes = this.personalList.length ? this.personalList : await this.storageService.getActivePersonal();
    this.opcionesDestino = vigentes
      .filter((x) => !x.cesado && x.id !== this.personalId)
      .map((x) => ({ valor: x.id!, texto: x.dni ? `${x.name} · DNI ${x.dni}` : (x.name ?? `Personal #${x.id}`) }));
  }

  async traspasarPendientes() {
    const destino = this.destinoPendientes.value;
    if (!this.personalId || !destino || this.traspasando) return;
    this.traspasando = true;
    try {
      if (await this.accesoPersonal.traspasar(this.personalId, destino)) {
        this.destinoPendientes.reset(null);
        await this.cargarPendientes();
      }
    } finally {
      this.traspasando = false;
    }
  }

  /** «Dar acceso y enviar contraseña» o «Reenviar contraseña temporal». */
  async enviarAcceso() {
    if (!this.acceso || this.enviandoAcceso) return;
    this.enviandoAcceso = true;
    try {
      const correo = this.personal?.correo_empresa ?? this.personalForm.value.email;
      if (await this.accesoPersonal.enviarAcceso(this.acceso, correo)) await this.cargarAcceso();
    } finally {
      this.enviandoAcceso = false;
    }
  }

  verUsuario() {
    if (this.acceso?.usuario_id) this.router.navigate(['/usuarios/editar', this.acceso.usuario_id]);
  }

  /** Nombres de los campos que impiden guardar, para decirle al usuario qué corregir. */
  camposInvalidos(): string[] {
    return Object.keys(this.personalForm.controls)
      .filter((campo) => this.personalForm.get(campo)?.invalid)
      .map((campo) => this.etiquetas[campo] ?? campo);
  }

  async guardar() {
    if (this.guardando) return;
    this.intentoGuardar = true;
    if (this.personalForm.invalid) {
      this.personalForm.markAllAsTouched();
      this.showToast(`Revisa: ${this.camposInvalidos().join(', ')}.`, 'warning');
      return;
    }
    this.guardando = true;
    try {
      await this.enviar();
    } finally {
      this.guardando = false;
    }
  }

  private async enviar() {

    const loading = await this.loadingController.create({
      message: this.isEditMode
        ? 'Actualizando personal...'
        : 'Guardando personal...',
    });
    await loading.present();

    try {
      const formData = this.personalForm.value;

      // Concatenar nombre completo
      const nombreCompleto =
        `${formData.apellido_paterno} ${formData.apellido_materno} ${formData.nombres}`.trim();

      // Preparar datos para enviar
      const personalData: any = {
        dni: formData.dni,
        name: nombreCompleto,
        nombres: formData.nombres,
        apellido_paterno: formData.apellido_paterno,
        apellido_materno: formData.apellido_materno,
        empresa_id: formData.empresa_id,
        area_id: formData.area_id,
        cargo_id: formData.cargo_id,
        tipo_de_trabajador_id: formData.tipo_de_trabajador_id,
        tipo_de_personal_id: formData.tipo_de_personal_id,
        planilla_id: formData.planilla_id,
        reporta_a: formData.reporta_a,
        correo_empresa: formData.email,
        celular_empresa: formData.telefono,
        fecha_ingreso: formData.fecha_ingreso,
        fecha_cese: formData.fecha_cese,
        cesado: formData.cesado || false,
        seleccionado: formData.seleccionado || false,
        importado: formData.importado || false,
        inspector: formData.inspector || false,
      };

      let response;
      if (this.isEditMode && this.personalId) {
        // Actualizar personal existente
        response = await this.apiService.updatePersonal(
          this.personalId,
          personalData,
        );
        // Si cambió el correo de alguien con usuario, el mensaje dice con qué correo entra ahora.
        this.showToast(response?.usuario_accion === 'correo_actualizado' ? response.message : 'Personal actualizado correctamente', 'success');
      } else {
        // Crear nuevo personal
        response = await this.apiService.createPersonal(personalData);
        this.showToast('Personal creado correctamente', 'success');
      }

      // Actualizar en storage local
      if (response && response.data) {
        await this.storageService.savePersonal([response.data]);
      }

      // Mostrar información sobre acción de usuario (si el backend creó o ajustó usuario)
      if (response && response.usuario_accion) {
        let infoMsg = '';
        switch (response.usuario_accion) {
          case 'usuario_creado':
            infoMsg =
              'Se creó un usuario de sistema para este personal y se le asignó el rol Operador.';
            break;
          case 'rol_actualizado_a_operador':
            infoMsg = 'El usuario existente cambió su rol a Operador.';
            break;
          case 'rol_asignado_operador':
            infoMsg = 'Se asignó el rol Operador al usuario existente.';
            break;
          case 'sin_cambios_por_rol_superior':
            infoMsg =
              'El usuario tiene rol administrador/supervisor: no se realizaron cambios en su rol.';
            break;
          default:
            infoMsg = '';
        }

        if (infoMsg) {
          const alert = await this.alertController.create({
            header: 'Información',
            message: infoMsg,
            buttons: ['Aceptar'],
          });
          await alert.present();
        }
      }

      // Regresar a la lista; antes, si tiene un correo de otro dominio sin acceso, se ofrece enviárselo.
      await loading.dismiss();
      const guardado = response?.data;
      if (guardado?.id && !guardado.cesado) {
        // Su correo era de alguien que dejó el puesto: se ofrece pasarle sus hallazgos abiertos.
        await this.accesoPersonal.ofrecerTraspaso(response?.pendientes_anterior, guardado.id, guardado.name);
        await this.accesoPersonal.ofrecerEnvio(guardado.id, guardado.correo_empresa);
      }
      this.router.navigate(['/personal']);
    } catch (error: any) {
      await loading.dismiss();
      console.error('Error guardando personal:', error);

      let errorMsg = 'Error al guardar personal';
      const errores = error?.error?.errors;
      if (errores && typeof errores === 'object') {
        errorMsg = ([] as unknown[]).concat(...Object.values(errores)).join(' ');
      } else if (error?.error?.message) {
        errorMsg = error.error.message;
      } else if (error?.message) {
        errorMsg = error.message;
      }

      this.showToast(errorMsg, 'danger');
    }
  }

  /**
   * Cancelar
   */
  cancelar() {
    this.router.navigate(['/personal']);
  }

  /**
   * Mostrar toast
   */
  async showToast(message: string, color: string = 'dark') {
    const toast = await this.toastController.create({
      message,
      duration: 3000,
      position: 'bottom',
      color,
    });
    await toast.present();
  }
}

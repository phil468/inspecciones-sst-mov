import {
  Component,
  OnInit,
  CUSTOM_ELEMENTS_SCHEMA,
  HostListener,
} from '@angular/core';
import {
  FormBuilder,
  FormGroup,
  Validators,
  ReactiveFormsModule,
  FormArray,
  FormsModule,
} from '@angular/forms';
import { Router, ActivatedRoute } from '@angular/router';
import {
  ToastController,
  LoadingController,
  AlertController,
  ModalController,
  ActionSheetController,
  IonHeader,
  IonToolbar,
  IonTitle,
  IonButtons,
  IonButton,
  IonIcon,
  IonContent,
  IonList,
  IonListHeader,
  IonItem,
  IonLabel,
  IonInput,
  IonTextarea,
  IonSelect,
  IonSelectOption,
  IonDatetime,
  IonDatetimeButton,
  IonModal,
  IonChip,
  IonThumbnail,
  IonCard,
  IonCardHeader,
  IonCardTitle,
  IonCardContent,
  IonAccordionGroup,
  IonAccordion,
  IonSpinner,
  IonNote,
  IonBackButton,
} from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { Camera, CameraResultType, CameraSource } from '@capacitor/camera';
import { DatabaseService } from '../../../services/database.service';
import { SyncService } from '../../../services/sync.service';
import { ApiService } from '../../../services/api.service';
import { AuthService } from '../../../services/auth.service';
import { NetworkService } from '../../../services/network.service';
import { InspeccionService } from '../../../services/inspeccion.service';
import { ImageService } from '../../../services/image.service';
import { PersonalService } from '../../../services/personal.service';
import { ESTADOS_HALLAZGO, colorEstado, estadoVisible, formatoDia, hoyLima, normalizarEstado, soloFecha } from '../../../models/estados-hallazgo';
import {
  Inspeccion,
  TipoInspeccion,
  ResultadoInspeccion,
  NivelRiesgo,
  EstadoResultado,
  InspeccionArea,
  InspeccionInspector,
} from '../../../models/inspeccion.model';
import { Empresa, Area, Personal } from '../../../models/catalogo.model';
import { v4 as uuidv4 } from 'uuid';
import { FotoPrivadaPipe } from '../../../pipes/foto-privada.pipe';
import { addIcons } from 'ionicons';
import {
  saveOutline,
  closeOutline,
  addOutline,
  trashOutline,
  cameraOutline,
  imagesOutline,
  searchOutline,
  checkmarkCircleOutline,
  checkmarkCircle,
  chevronForwardOutline,
  constructOutline,
  eyeOutline,
  personOutline,
  businessOutline,
  peopleOutline,
  clipboardOutline,
  closeCircleOutline,
  closeCircle,
  time,
  lockClosedOutline,
  mailOutline,
  documentTextOutline,
  createOutline,
} from 'ionicons/icons';
import { AreaSelectionModalComponent } from './area-selection-modal/area-selection-modal.component';
import { InspectorSelectionModalComponent } from './inspector-selection-modal/inspector-selection-modal.component';
import { SignaturePadComponent } from '../../../components/signature-pad/signature-pad.component';
import { CampoBuscableComponent, OpcionBuscable, VALOR_OTRO } from '../../../components/campo-buscable/campo-buscable.component';
import { FirmaGuardadaComponent } from '../../../components/firma-guardada/firma-guardada.component';
import { aHoraLocal, ahoraLocal, aUtcIso, formatoFecha } from '../../../models/zona-horaria';

@Component({
  selector: 'app-inspeccion-form',
  templateUrl: './inspeccion-form.page.html',
  styleUrls: ['./inspeccion-form.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [
    CommonModule,
    FotoPrivadaPipe,
    ReactiveFormsModule,
    FormsModule,
    IonHeader,
    IonToolbar,
    IonTitle,
    IonButtons,
    IonButton,
    IonIcon,
    IonContent,
    IonList,
    IonListHeader,
    IonItem,
    IonLabel,
    IonInput,
    IonTextarea,
    IonSelect,
    IonSelectOption,
    IonDatetime,
    IonDatetimeButton,
    IonModal,
    IonChip,
    IonThumbnail,
    IonCard,
    IonCardHeader,
    IonCardTitle,
    IonCardContent,
    IonNote,
    IonBackButton,
    SignaturePadComponent,
    CampoBuscableComponent,
    FirmaGuardadaComponent,
  ],
})
export class InspeccionFormPage implements OnInit {
  static readonly OBJETIVO_POR_DEFECTO =
    'Verificar el cumplimiento de las normas, reglamentos y procedimientos de seguridad';

  inspeccionForm!: FormGroup;
  empresas: Empresa[] = [];
  areas: Area[] = [];
  areasFiltradas: Area[] = [];
  sedes: any[] = [];
  personalList: Personal[] = [];
  /** Opciones (ordenadas por el campo) de los selectores con buscador. */
  opcionesSedes: OpcionBuscable[] = [];
  opcionesAreas: OpcionBuscable[] = [];
  readonly valorOtro = VALOR_OTRO;

  /** Responsable del registro: quien registra la inspección (por defecto, el usuario). */
  registro: { personal_id: number; fecha_firma?: string; firma_digital?: string } | null = null;
  /** Firma guardada del usuario (con su consentimiento), para «Usar mi firma guardada». */

  isOnline = false;
  isEditMode = false;
  inspeccionId: string | null = null;
  inspeccionOriginal: Inspeccion | null = null;

  tiposInspeccion: TipoInspeccion[] = ['Planeada', 'No Planeada', 'Gerencia', 'Comité SST', 'Otro'];
  nivelesRiesgo: NivelRiesgo[] = ['Alto', 'Medio', 'Bajo'];
  estadosResultado: EstadoResultado[] = ESTADOS_HALLAZGO;
  readonly hoy = hoyLima();
  readonly formatoDia = formatoDia;

  /** Hallazgos que ya estaban cerrados en el servidor: solo el administrador los modifica. */
  private cerradosEnServidor = new Set<string>();

  // Arrays para gestionar selecciones múltiples
  areasSeleccionadas: Area[] = [];
  inspectoresSeleccionados: Personal[] = [];
  resultados: ResultadoInspeccion[] = [];

  // Firmas de inspectores: { personal_id: { fecha_firma, firma_digital } }
  firmasInspectores: Record<
    number,
    { fecha_firma?: string; firma_digital?: string }
  > = {};
  hasUnsavedChanges = false;
  private isSaving = false;

  constructor(
    private fb: FormBuilder,
    private router: Router,
    private route: ActivatedRoute,
    private databaseService: DatabaseService,
    private syncService: SyncService,
    private apiService: ApiService,
    private authService: AuthService,
    private networkService: NetworkService,
    private inspeccionService: InspeccionService,
    private imageService: ImageService,
    private toastController: ToastController,
    private loadingController: LoadingController,
    private alertController: AlertController,
    private actionSheetController: ActionSheetController,
    private modalController: ModalController,
    private personalService: PersonalService,
  ) {
    addIcons({
      'save-outline': saveOutline,
      'close-outline': closeOutline,
      'add-outline': addOutline,
      'trash-outline': trashOutline,
      'camera-outline': cameraOutline,
      'images-outline': imagesOutline,
      'search-outline': searchOutline,
      'checkmark-circle-outline': checkmarkCircleOutline,
      'checkmark-circle': checkmarkCircle,
      'chevron-forward-outline': chevronForwardOutline,
      'construct-outline': constructOutline,
      'eye-outline': eyeOutline,
      'person-outline': personOutline,
      'business-outline': businessOutline,
      'people-outline': peopleOutline,
      'clipboard-outline': clipboardOutline,
      'close-circle-outline': closeCircleOutline,
      'close-circle': closeCircle,
      time: time,
      'lock-closed-outline': lockClosedOutline,
      'mail-outline': mailOutline,
      'document-text-outline': documentTextOutline,
      'create-outline': createOutline,
    });
  }

  async ngOnInit() {
    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.isEditMode = true;
      this.inspeccionId = id;
    }

    this.initForm();
    await this.loadCatalogos();
    this.checkConnectivity();

    if (this.isEditMode && this.inspeccionId) {
      await this.loadInspeccion(this.inspeccionId);
    }
    await this.aplicarReglasDeRol();

    // Quien registra una inspección nueva es su responsable del registro.
    const propio = this.authService.currentUserValue?.personal_id;
    if (!this.isEditMode && propio) this.registro = { personal_id: propio };
  }

  // ==================== REGLAS POR ROL ====================
  // Administrador: planeada o no planeada; la planeada exige inspectores y vigencia.
  // Supervisor: planeada o no planeada, siempre con vigencia; elige los inspectores.
  // Inspector (otros roles): solo crea no planeadas, sin vigencia, y él es el inspector.
  // En una inspección existente el inspector firma, pero no cambia tipo, vigencia ni inspectores.
  // El servidor aplica las mismas reglas al sincronizar.

  get perfil(): 'administrador' | 'supervisor' | 'inspector' {
    if (this.authService.isAdmin()) return 'administrador';
    if (this.authService.isSupervisor()) return 'supervisor';
    return 'inspector';
  }

  /** El inspector no puede cambiar el tipo, la vigencia ni los inspectores. */
  get planificacionBloqueada(): boolean {
    return this.perfil === 'inspector';
  }

  get vigenciaObligatoria(): boolean {
    const tipo = this.inspeccionForm?.get('tipo_inspeccion')?.value;
    return this.perfil === 'supervisor' || (this.perfil === 'administrador' && tipo === 'Planeada');
  }

  get inspectoresObligatorios(): boolean {
    return this.perfil === 'administrador' && this.inspeccionForm?.get('tipo_inspeccion')?.value === 'Planeada';
  }

  /** La vigencia es para asignar inspecciones: solo la ven el administrador y el supervisor. */
  get mostrarVigencia(): boolean {
    return this.perfil !== 'inspector';
  }

  private async aplicarReglasDeRol(): Promise<void> {
    if (this.perfil !== 'inspector') return;

    if (!this.isEditMode) {
      this.tiposInspeccion = ['No Planeada'];
      this.inspeccionForm.patchValue(
        { tipo_inspeccion: 'No Planeada', vigencia_desde: null, vigencia_hasta: null },
        { emitEvent: false },
      );
      const personalId = this.authService.currentUserValue?.personal_id;
      const propio = personalId
        ? (this.personalList.find((p) => p.id === personalId) ??
          (await this.databaseService.personal.get(personalId)))
        : undefined;
      this.inspectoresSeleccionados = propio ? [propio] : [];
      if (!propio) {
        await this.showToast(
          'Tu usuario no está vinculado a una ficha de personal: pide al administrador que la vincule para poder registrar inspecciones.',
          'warning',
        );
      }
    }

    for (const campo of ['tipo_inspeccion', 'tipo_inspeccion_otro', 'vigencia_desde', 'vigencia_hasta']) {
      this.inspeccionForm.get(campo)?.disable({ emitEvent: false });
    }
  }

  /** Mensaje si la planificación no cumple las reglas del rol, o null si está bien. */
  private errorDePlanificacion(datos: any): string | null {
    if (this.perfil === 'inspector') {
      if (!this.isEditMode && this.inspectoresSeleccionados.length === 0) {
        return 'Tu usuario no está vinculado a una ficha de personal. Pide al administrador que la vincule.';
      }
      return null;
    }
    if (this.inspectoresObligatorios && this.inspectoresSeleccionados.length === 0) {
      return 'Una inspección planeada debe tener al menos un inspector asignado.';
    }
    if (this.vigenciaObligatoria) {
      if (!datos.vigencia_desde || !datos.vigencia_hasta) {
        return 'Indica la vigencia de la inspección (desde y hasta).';
      }
      if (new Date(datos.vigencia_hasta) < new Date(datos.vigencia_desde)) {
        return 'La vigencia «hasta» no puede ser anterior a «desde».';
      }
    }
    return null;
  }

  // Devuelve un ISO string usando el offset UTC-5 por defecto

  initForm() {
    // Inicializar con fecha actual en UTC-5 solo si NO estamos en modo edición
    // Hora de pared en la zona elegida en la cabecera (se guarda en UTC al grabar).
    const now = this.isEditMode ? undefined : ahoraLocal();

    this.inspeccionForm = this.fb.group({
      empresa_id: ['', Validators.required],
      fundo_id: [''],
      sede_otro: [''],
      tipo_inspeccion: ['Planeada', Validators.required],
      tipo_inspeccion_otro: [''],
      vigencia_desde: [now],
      vigencia_hasta: [now],
      zona_inspeccionada: [''],
      fecha_hora_inspeccion: [now],
      comentario: [''],
      objetivo: [this.isEditMode ? '' : InspeccionFormPage.OBJETIVO_POR_DEFECTO],
      descripcion_causa: [''],
      conclusiones_recomendaciones: [''],
    });

    // Listener para filtrar áreas cuando cambia la empresa
    this.inspeccionForm
      .get('empresa_id')
      ?.valueChanges.subscribe((empresaId) => {
        this.filterAreas(empresaId);
        // Limpiar áreas seleccionadas si cambia la empresa
        this.areasSeleccionadas = this.areasSeleccionadas.filter(
          (area) => area.empresa_id === empresaId,
        );
      });

    // Listener para habilitar/deshabilitar campo "otro"
    this.inspeccionForm
      .get('tipo_inspeccion')
      ?.valueChanges.subscribe((tipo) => {
        const otroControl = this.inspeccionForm.get('tipo_inspeccion_otro');
        if (tipo === 'Otro') {
          otroControl?.setValidators([Validators.required]);
        } else {
          otroControl?.clearValidators();
          otroControl?.setValue('');
        }
        otroControl?.updateValueAndValidity();
      });

    this.inspeccionForm.valueChanges.subscribe(() => {
      if (!this.isSaving) {
        this.hasUnsavedChanges = true;
      }
    });
  }

  /**
   * Mostrar action sheet para seleccionar origen de la foto (Cámara o Galería)
   */
  async openPhotoSourceModal(
    resultado: ResultadoInspeccion,
    tipo: 'inicial' | 'final',
  ) {
    const actionSheet = await this.actionSheetController.create({
      header: 'Seleccionar origen',
      buttons: [
        {
          text: 'Cámara',
          icon: 'camera-outline',
          handler: () => this.tomarFoto(resultado, tipo, 'camera'),
        },
        {
          text: 'Galería',
          icon: 'images-outline',
          handler: () => this.tomarFoto(resultado, tipo, 'gallery'),
        },
        {
          text: 'Cancelar',
          icon: 'close-outline',
          role: 'cancel',
        },
      ],
    });

    await actionSheet.present();
  }

  async loadCatalogos() {
    const loading = await this.loadingController.create({
      message: 'Cargando datos...',
    });
    await loading.present();

    try {
      this.empresas = await this.databaseService.getEmpresas();
      this.areas = await this.databaseService.getAreas();
      this.sedes = await this.databaseService.getFundos();
      this.personalList = await this.databaseService.personal.toArray();

      // Si está online y no hay datos, descargar del servidor
      if (this.isOnline && this.empresas.length === 0) {
        await this.syncService.downloadCatalogos();
        this.empresas = await this.databaseService.getEmpresas();
        this.areas = await this.databaseService.getAreas();
        this.sedes = await this.databaseService.getFundos();
        this.personalList = await this.databaseService.personal.toArray();
      }
      this.opcionesSedes = this.sedes
        .filter((s: any) => s.activo !== false)
        .map((s: any) => ({ valor: s.id, texto: s.nombre }));
      // Con una sola empresa registrada, se elige sola.
      if (!this.isEditMode && this.empresas.length === 1 && !this.inspeccionForm.get('empresa_id')?.value) {
        this.inspeccionForm.patchValue({ empresa_id: this.empresas[0].id });
        this.inspeccionForm.markAsPristine();
        this.hasUnsavedChanges = false;
      }
    } catch (error) {
      console.error('Error al cargar catálogos:', error);
      await this.showToast('Error al cargar catálogos', 'danger');
    } finally {
      await loading.dismiss();
    }
  }

  checkConnectivity() {
    this.networkService.isOnline$.subscribe((status: boolean) => {
      this.isOnline = status;
    });
  }

  filterAreas(empresaId: number) {
    if (empresaId) {
      this.areasFiltradas = this.areas.filter(
        //filtro por idempresa y por áreas activas
        (area) => area.empresa_id === empresaId && area.activo,
      );
    } else {
      this.areasFiltradas = [];
    }
    this.opcionesAreas = this.areasFiltradas.map((a) => ({ valor: a.id, texto: a.name }));
  }

  async loadInspeccion(id: string) {
    const loading = await this.loadingController.create({
      message: 'Cargando inspección...',
    });
    await loading.present();

    try {
      // Si estamos online, refrescar la inspección desde el servidor antes de cargar
      // SOLO si la inspección local ya está sincronizada (synced: true).
      // Si tiene cambios pendientes (synced: false), no sobreescribir con datos del servidor.
      if (this.isOnline) {
        // Determinar el local_id: si el id parece UUID lo usamos directamente,
        // si no, buscamos primero en IndexedDB para obtener el local_id
        let localIdParaRefresh = id;
        let inspeccionLocal: any = null;
        const esUuid =
          /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(
            id,
          );
        if (!esUuid) {
          inspeccionLocal = await this.databaseService.inspecciones.get(
            Number(id),
          );
          if (inspeccionLocal?.local_id) {
            localIdParaRefresh = inspeccionLocal.local_id;
          }
        } else {
          // Buscar por local_id para verificar el estado de synced
          const todas = await this.databaseService.inspecciones.toArray();
          inspeccionLocal = todas.find((i: any) => i.local_id === id);
        }

        // Solo refrescar si la inspección local ya está sincronizada
        if (inspeccionLocal?.synced === false) {
          console.log(
            '⚠️ Inspección tiene cambios pendientes (synced: false), no se sobreescribe con datos del servidor',
          );
        } else {
          try {
            loading.message = 'Actualizando desde el servidor...';
            const refreshed =
              await this.syncService.refreshSingleInspeccion(
                localIdParaRefresh,
              );
            if (refreshed) {
              console.log(
                '✅ Inspección actualizada desde el servidor antes de cargar',
              );
            }
          } catch (refreshError) {
            console.warn(
              'No se pudo refrescar desde el servidor, usando datos locales:',
              refreshError,
            );
          }
        }
      }

      loading.message = 'Cargando inspección...';

      const inspecciones = await this.databaseService.getInspecciones();
      const inspeccion = inspecciones.find(
        (i: Inspeccion) => i.id?.toString() === id || i.local_id === id,
      );

      if (!inspeccion) {
        await this.showToast('Inspección no encontrada', 'danger');
        this.router.navigate(['/inspecciones']);
        return;
      }

      this.inspeccionOriginal = inspeccion;
      const reg = inspeccion.responsable_registro;
      this.registro = reg?.personal_id
        ? { personal_id: reg.personal_id, fecha_firma: reg.fecha_firma, firma_digital: reg.firma_digital }
        : null;

      // Filtrar áreas por empresa
      this.filterAreas(inspeccion.empresa_id);


      // Llenar el formulario con un pequeño delay para que los ion-datetime se actualicen correctamente
      setTimeout(() => {
        this.inspeccionForm.patchValue({
          empresa_id: inspeccion.empresa_id,
          fundo_id: inspeccion.fundo_id ?? (inspeccion.sede_otro ? VALOR_OTRO : ''),
          sede_otro: inspeccion.sede_otro ?? '',
          tipo_inspeccion: inspeccion.tipo_inspeccion,
          tipo_inspeccion_otro: inspeccion.tipo_inspeccion_otro,
          vigencia_desde: aHoraLocal(inspeccion.vigencia_desde),
          vigencia_hasta: aHoraLocal(inspeccion.vigencia_hasta),
          zona_inspeccionada: inspeccion.zona_inspeccionada,
          // Guardada en UTC: se muestra en la zona elegida en la cabecera.
          fecha_hora_inspeccion: aHoraLocal(inspeccion.fecha_hora_inspeccion),
          comentario: inspeccion.comentario,
          objetivo: inspeccion.objetivo,
          descripcion_causa: inspeccion.descripcion_causa,
          conclusiones_recomendaciones: inspeccion.conclusiones_recomendaciones,
        });

        // Forzar actualización de los controles
        this.inspeccionForm.updateValueAndValidity();
        this.inspeccionForm.markAsPristine();
        this.hasUnsavedChanges = false;
      }, 150);

      // Cargar áreas, inspectores y resultados desde IndexedDB
      if (inspeccion.id) {
        // Cargar áreas seleccionadas
        const inspeccionAreas =
          await this.databaseService.getInspeccionAreasByInspeccion(
            inspeccion.id,
          );
        this.areasSeleccionadas = [];
        for (const ia of inspeccionAreas) {
          const area = this.areas.find((a) => a.id === ia.area_id);
          if (area) {
            this.areasSeleccionadas.push(area);
          }
        }

        // Cargar inspectores seleccionados
        const inspeccionInspectores =
          await this.databaseService.getInspeccionInspectoresByInspeccion(
            inspeccion.id,
          );
        this.inspectoresSeleccionados = [];
        this.firmasInspectores = {};
        for (const ii of inspeccionInspectores) {
          const personal = this.personalList.find(
            (p) => p.id === ii.personal_id,
          );
          if (personal) {
            this.inspectoresSeleccionados.push(personal);
            if (ii.fecha_firma || ii.firma_digital) {
              this.firmasInspectores[personal.id!] = {
                fecha_firma: ii.fecha_firma,
                firma_digital: ii.firma_digital,
              };
            }
          }
        }

        // Cargar resultados
        const resultadosRaw =
          await this.databaseService.getResultadosByInspeccion(inspeccion.id);

        // Normalizar resultados: convertir snake_case a camelCase
        this.resultados = resultadosRaw.map((resultado: any) => {
          // Estados anteriores (Pendiente, Ejecutado...) → Abierto / Cerrado.
          resultado.estado = normalizarEstado(resultado.estado);
          resultado.fecha_limite = soloFecha(resultado.fecha_limite);
          resultado.fecha_cierre = soloFecha(resultado.fecha_cierre);

          // Normalizar fotoFinalAprobador
          if (resultado.foto_final_aprobador && !resultado.fotoFinalAprobador) {
            resultado.fotoFinalAprobador = resultado.foto_final_aprobador;
          }

          // Normalizar fotoInicialAprobador
          if (
            resultado.foto_inicial_aprobador &&
            !resultado.fotoInicialAprobador
          ) {
            resultado.fotoInicialAprobador = resultado.foto_inicial_aprobador;
          }

          return resultado;
        });
        this.cerradosEnServidor = new Set(
          this.resultados.filter((r) => r.id && r.estado === 'Cerrado').map((r) => r.local_id),
        );
        if (this.inspeccionCerrada) this.bloquearFormulario();
      }
    } catch (error) {
      console.error('Error al cargar inspección:', error);
      await this.showToast('Error al cargar inspección', 'danger');
      this.router.navigate(['/inspecciones']);
    } finally {
      await loading.dismiss();
    }
  }

  async guardar(navigateAfterSave: boolean = true): Promise<boolean> {
    if (this.inspeccionForm.invalid) {
      await this.showToast(
        'Por favor completa todos los campos requeridos',
        'warning',
      );
      return false;
    }

    // Validar que todos los resultados tengan descripción
    const resultadosSinDescripcion = this.resultados.filter(
      (r, i) => !r.descripcion || r.descripcion.trim() === '',
    );
    if (resultadosSinDescripcion.length > 0) {
      const indices = this.resultados
        .map((r, i) =>
          !r.descripcion || r.descripcion.trim() === '' ? i + 1 : null,
        )
        .filter((i) => i !== null);
      await this.showToast(
        `La descripción es obligatoria en el resultado #${indices.join(', #')}`,
        'warning',
      );
      return false;
    }

    const errorHallazgos = this.errorDeHallazgos();
    if (errorHallazgos) {
      await this.showToast(errorHallazgos, 'warning');
      return false;
    }

    const datosSede = this.inspeccionForm.getRawValue();
    if (datosSede.fundo_id === VALOR_OTRO && !(datosSede.sede_otro || '').trim()) {
      await this.showToast('Escribe el nombre de la sede', 'warning');
      return false;
    }

    const errorPlanificacion = this.errorDePlanificacion(this.inspeccionForm.getRawValue());
    if (errorPlanificacion) {
      await this.showToast(errorPlanificacion, 'warning');
      return false;
    }

    const loading = await this.loadingController.create({
      message: 'Guardando inspección...',
    });
    await loading.present();

    try {
      this.isSaving = true;
      // getRawValue incluye los campos bloqueados por rol (tipo y vigencia del inspector).
      const formData = this.inspeccionForm.getRawValue();
      const user = this.authService.currentUserValue;

      // Obtener datos de la empresa seleccionada para snapshot
      const empresa = this.empresas.find((e) => e.id === formData.empresa_id);

      const inspeccionData: Inspeccion = {
        local_id:
          this.isEditMode && this.inspeccionOriginal
            ? this.inspeccionOriginal.local_id
            : uuidv4(),
        user_id: user?.id || 0,
        empresa_id: formData.empresa_id,
        area_id: this.areasDeLosHallazgos()[0]?.id ?? null, // compatibilidad: la primera área
        tipo_inspeccion: formData.tipo_inspeccion,
        tipo_inspeccion_otro: formData.tipo_inspeccion_otro,
        // El ion-datetime da la hora de pared de la zona elegida: se guarda en UTC.
        vigencia_desde: aUtcIso(formData.vigencia_desde),
        vigencia_hasta: aUtcIso(formData.vigencia_hasta),
        // Snapshot de empresa
        razon_social: empresa?.razon_social,
        ruc: empresa?.ruc,
        domicilio: empresa?.domicilio,
        actividad_economica: empresa?.actividad_economica,
        // Datos de inspección
        fundo_id: formData.fundo_id && formData.fundo_id !== VALOR_OTRO ? formData.fundo_id : null,
        sede_otro: formData.fundo_id === VALOR_OTRO ? (formData.sede_otro || '').trim() || null : null,
        zona_inspeccionada: formData.zona_inspeccionada,
        // Ya no se pide: se conserva el de las inspecciones anteriores.
        numero_registro: this.inspeccionOriginal?.numero_registro,
        fecha_hora_inspeccion: aUtcIso(formData.fecha_hora_inspeccion),
        responsable_registro: this.registro
          ? {
              personal_id: this.registro.personal_id,
              fecha_firma: this.registro.fecha_firma,
              firma_digital: this.registro.firma_digital,
            }
          : null,
        comentario: formData.comentario,
        objetivo: formData.objetivo,
        descripcion_causa: formData.descripcion_causa,
        conclusiones_recomendaciones: formData.conclusiones_recomendaciones,
        synced: false,
        created_at:
          this.isEditMode && this.inspeccionOriginal?.created_at
            ? this.inspeccionOriginal.created_at
            : new Date().toISOString(),
        updated_at: new Date().toISOString(),
      };

      if (this.isEditMode && this.inspeccionOriginal) {
        // Actualizar en IndexedDB
        const inspeccionActualizada = {
          ...this.inspeccionOriginal,
          ...inspeccionData,
        };
        await this.databaseService.updateInspeccion(inspeccionActualizada);

        // Guardar relaciones
        await this.guardarRelaciones(inspeccionActualizada.local_id);

        await this.showToast('Inspección actualizada', 'success');
      } else {
        // Guardar nuevo en IndexedDB
        await this.databaseService.saveInspeccion(inspeccionData);

        // Guardar relaciones
        await this.guardarRelaciones(inspeccionData.local_id);

        await this.showToast('Inspección guardada', 'success');
      }

      // Si está online, intentar sincronizar inmediatamente
      if (this.isOnline) {
        try {
          await this.syncService.syncInspecciones();
          console.log('✅ Inspección sincronizada automáticamente');
        } catch (error) {
          console.warn(
            '⚠️ No se pudo sincronizar automáticamente, se sincronizará más tarde',
            error,
          );
        }
      }

      this.hasUnsavedChanges = false;
      this.inspeccionForm.markAsPristine();

      if (navigateAfterSave) {
        this.router.navigate(['/inspecciones']);
      }

      return true;
    } catch (error: any) {
      console.error('Error al guardar:', error);
      await this.showToast('Error al guardar: ' + error.message, 'danger');
      return false;
    } finally {
      this.isSaving = false;
      await loading.dismiss();
    }
  }

  async guardarRelaciones(inspeccionLocalId: string) {
    // Obtener la inspección guardada para tener su ID de IndexedDB
    const inspeccion = await this.databaseService.inspecciones
      .where('local_id')
      .equals(inspeccionLocalId)
      .first();

    if (!inspeccion || !inspeccion.id) {
      console.error(
        'No se pudo encontrar la inspección para guardar relaciones',
      );
      return;
    }

    const inspeccionIndexedDBId = inspeccion.id;

    // Si estamos en modo edición, limpiar relaciones antiguas
    if (this.isEditMode) {
      await this.databaseService.inspeccion_areas
        .where('inspeccion_id')
        .equals(inspeccionIndexedDBId)
        .delete();

      await this.databaseService.inspeccion_inspectores
        .where('inspeccion_id')
        .equals(inspeccionIndexedDBId)
        .delete();

      await this.databaseService.resultados_inspeccion
        .where('inspeccion_id')
        .equals(inspeccionIndexedDBId)
        .delete();
    }

    // 1. Áreas de la inspección: las de sus hallazgos (la sección "Áreas inspeccionadas" ya no se muestra).
    this.areasSeleccionadas = this.areasDeLosHallazgos();
    const inspeccionAreas: InspeccionArea[] = this.areasSeleccionadas.map(
      (area) => ({
        local_id: uuidv4(),
        inspeccion_id: inspeccionIndexedDBId,
        area_id: area.id,
        synced: false,
      }),
    );
    if (inspeccionAreas.length > 0) {
      await this.databaseService.saveInspeccionAreas(inspeccionAreas);
    }

    // 2. Guardar inspectores seleccionados
    const inspectores: InspeccionInspector[] = this.inspectoresSeleccionados
      .filter((personal) => personal.id !== undefined)
      .map((personal) => ({
        local_id: uuidv4(),
        inspeccion_id: inspeccionIndexedDBId,
        personal_id: personal.id!,
        fecha_firma: this.firmasInspectores[personal.id!]?.fecha_firma,
        firma_digital: this.firmasInspectores[personal.id!]?.firma_digital,
        synced: false,
      }));
    if (inspectores.length > 0) {
      await this.databaseService.saveInspeccionInspectores(inspectores);
    }

    // 3. Guardar resultados/hallazgos
    const resultadosConId = this.resultados.map((r) => {
      // Crear copia limpia del resultado
      const resultadoLimpio: any = {
        ...r,
        inspeccion_id: inspeccionIndexedDBId,
      };

      return resultadoLimpio;
    });

    if (resultadosConId.length > 0) {
      await this.databaseService.saveResultadosInspeccion(resultadosConId);
    }
  }

  @HostListener('window:beforeunload', ['$event'])
  beforeUnload(event: BeforeUnloadEvent) {
    if (this.hasPendingChanges()) {
      event.preventDefault();
      event.returnValue = true;
    }
  }

  hasPendingChanges(): boolean {
    return this.hasUnsavedChanges || this.inspeccionForm?.dirty;
  }

  async canDeactivate(): Promise<boolean> {
    if (!this.hasPendingChanges()) {
      return true;
    }

    return await this.confirmLeaveWithUnsavedChanges();
  }

  private async confirmLeaveWithUnsavedChanges(): Promise<boolean> {
    return await new Promise<boolean>(async (resolve) => {
      const alert = await this.alertController.create({
        header: '¿Desea guardar el avance?',
        message:
          'Tiene cambios sin guardar. Si sale o actualiza la página, la información ingresada se perderá.',
        buttons: [
          {
            text: 'Cancelar',
            role: 'cancel',
            handler: () => resolve(false),
          },
          {
            text: 'Salir sin guardar',
            role: 'destructive',
            handler: () => {
              this.hasUnsavedChanges = false;
              this.inspeccionForm.markAsPristine();
              resolve(true);
            },
          },
          {
            text: 'Guardar avance',
            handler: async () => {
              const saved = await this.guardar(false);
              resolve(saved);
            },
          },
        ],
      });

      await alert.present();
    });
  }

  markUnsavedChanges() {
    if (!this.isSaving) {
      this.hasUnsavedChanges = true;
    }
  }

  async cancelar() {
    if (await this.canDeactivate()) {
      this.router.navigate(['/inspecciones']);
    }
  }

  // ========== GESTIÓN DE ÁREAS MÚLTIPLES (MODAL) ==========
  async openAreaSelectionModal() {
    const modal = await this.modalController.create({
      component: AreaSelectionModalComponent,
      componentProps: {
        areas: this.areasFiltradas,
        areasSeleccionadas: [...this.areasSeleccionadas], // Clonar para no modificar directamente
      },
    });

    await modal.present();

    const { data } = await modal.onWillDismiss();
    if (data && data.areas) {
      this.areasSeleccionadas = data.areas;
      this.ajustarAreasDeHallazgos();
      this.markUnsavedChanges();
    }
  }

  /**
   * Cada hallazgo indica su área (formato SIG-FR-056). Si se quita un área de la inspección, sus
   * hallazgos quedan sin área; si la inspección tiene una sola, los hallazgos sin área toman esa.
   */
  private ajustarAreasDeHallazgos(): void {
    const ids = new Set(this.areasSeleccionadas.map((a) => a.id));
    const unica = this.areasSeleccionadas.length === 1 ? this.areasSeleccionadas[0].id : undefined;
    for (const resultado of this.resultados) {
      if (resultado.area_id != null && !ids.has(resultado.area_id)) resultado.area_id = undefined;
      if (resultado.area_id == null && unica != null) resultado.area_id = unica;
    }
  }

  /** Áreas distintas de los hallazgos, en orden de aparición. */
  private areasDeLosHallazgos(): Area[] {
    const ids = [...new Set(this.resultados.map((r) => r.area_id).filter((id): id is number => id != null))];
    const areas = ids.map((id) => this.areas.find((a) => a.id === id)).filter((a): a is Area => !!a);
    // Inspecciones anteriores sin área por hallazgo: se conservan sus áreas.
    return areas.length > 0 ? areas : this.areasSeleccionadas;
  }

  areaEnLista(areaId: number): boolean {
    return this.areasFiltradas.some((a) => a.id === areaId);
  }

  /** Nombre del área de un hallazgo (también si el área ya no está activa). */
  nombreArea(areaId?: number | null): string {
    return areaId == null ? '' : (this.areas.find((a) => a.id === areaId)?.name ?? '');
  }

  getAreasSeleccionadasText(): string {
    if (this.areasSeleccionadas.length === 0) {
      return 'Seleccionar Áreas';
    }
    if (this.areasSeleccionadas.length === 1) {
      return this.areasSeleccionadas[0].name;
    }
    return `${this.areasSeleccionadas.length} áreas seleccionadas`;
  }

  getAreasNombresLista(): string {
    return this.areasSeleccionadas.map((a) => a.name).join(', ');
  }

  // ========== GESTIÓN DE INSPECTORES (MODAL) ==========
  async openInspectorSelectionModal() {
    if (this.planificacionBloqueada) {
      await this.showToast(
        this.isEditMode
          ? 'Los inspectores los asigna el administrador o el supervisor.'
          : 'Como inspector, tú eres el inspector de esta inspección.',
        'medium',
      );
      return;
    }
    const modal = await this.modalController.create({
      component: InspectorSelectionModalComponent,
      componentProps: {
        personalList: this.personalList,
        inspectoresSeleccionados: [...this.inspectoresSeleccionados], // Clonar
      },
    });

    await modal.present();

    const { data } = await modal.onWillDismiss();
    if (data && data.inspectores) {
      this.inspectoresSeleccionados = data.inspectores;
      this.markUnsavedChanges();
    }
  }

  getInspectoresSeleccionadosText(): string {
    if (this.inspectoresSeleccionados.length === 0) {
      return 'Seleccionar Inspectores';
    }
    if (this.inspectoresSeleccionados.length === 1) {
      return this.getNombreCompleto(this.inspectoresSeleccionados[0]);
    }
    return `${this.inspectoresSeleccionados.length} inspectores seleccionados`;
  }

  getInspectoresNombresLista(): string {
    return this.inspectoresSeleccionados
      .map((p) => this.getNombreCompleto(p))
      .join(', ');
  }

  getNombreCompleto(personal: Personal): string {
    return `${personal.nombres || ''} ${personal.apellido_paterno || ''} ${
      personal.apellido_materno || ''
    }`.trim();
  }

  // ========== FIRMA DE INSPECTORES ==========
  onFirmaChange(personalId: number, firma: string | undefined) {
    if (!this.firmasInspectores[personalId]) {
      this.firmasInspectores[personalId] = {};
    }
    this.firmasInspectores[personalId].firma_digital = firma;
    if (firma) {
      this.firmasInspectores[personalId].fecha_firma = hoyLima();
    } else {
      this.firmasInspectores[personalId].fecha_firma = undefined;
    }
    this.markUnsavedChanges();
  }

  /** Es la ficha de quien inició sesión (su firma guardada funciona también sin conexión). */
  esMiFicha(personalId?: number | null): boolean {
    return !!personalId && personalId === this.authService.currentUserValue?.personal_id;
  }

  /** Persona del responsable del registro (de la lista de personal). */
  get personaRegistro(): Personal | undefined {
    return this.registro ? this.personalList.find((p) => p.id === this.registro!.personal_id) : undefined;
  }

  async elegirResponsableRegistro() {
    const actual = this.personaRegistro;
    const modal = await this.modalController.create({
      component: InspectorSelectionModalComponent,
      componentProps: {
        personalList: this.personalList,
        inspectoresSeleccionados: actual ? [actual] : [],
        filtrarSoloInspectores: false,
        buscarEnDirectorio: true,
        empresaId: this.inspeccionForm.get('empresa_id')?.value ?? null,
        seleccionUnica: true,
      },
    });
    await modal.present();
    const { data } = await modal.onWillDismiss();
    if (!data?.inspectores) return;
    const elegido: Personal | undefined = data.inspectores[0];
    if (!elegido?.id) {
      this.registro = null;
    } else if (elegido.id !== this.registro?.personal_id) {
      // Otra persona: la firma anterior no le corresponde.
      if (!this.personalList.some((p) => p.id === elegido.id)) this.personalList = [...this.personalList, elegido];
      this.registro = { personal_id: elegido.id };
    }
    this.markUnsavedChanges();
  }

  onFirmaRegistro(firma: string | undefined) {
    if (!this.registro) return;
    this.registro = { ...this.registro, firma_digital: firma, fecha_firma: firma ? hoyLima() : undefined };
    this.markUnsavedChanges();
  }

  /** dd/MM/aaaa de una fecha de firma (AAAA-MM-DD o ISO). */
  fechaFirma(valor?: string): string {
    return /^\d{4}-\d{2}-\d{2}$/.test(valor ?? '') ? formatoDia(valor) : formatoFecha(valor, '');
  }

  // ========== GESTIÓN DE RESULTADOS/HALLAZGOS ==========
  agregarResultado() {
    const nuevoResultado: ResultadoInspeccion = {
      local_id: uuidv4(),
      inspeccion_id: 0, // Se asignará al guardar
      descripcion: '',
      nivel_riesgo: 'Medio',
      estado: 'Abierto',
      synced: false,
      responsable_id: undefined,
      responsable: undefined,
      // El área se completa con la del responsable al elegirlo.
      area_id: undefined,
    };

    this.resultados.push(nuevoResultado);
    this.markUnsavedChanges();
  }

  eliminarResultado(index: number) {
    this.resultados.splice(index, 1);
    this.markUnsavedChanges();
  }

  async tomarFoto(
    resultado: ResultadoInspeccion,
    tipo: 'inicial' | 'final',
    source: 'camera' | 'gallery' = 'camera',
  ) {
    try {
      // Solicitar permisos y capturar foto
      const image = await Camera.getPhoto({
        quality: 80,
        allowEditing: false,
        resultType: CameraResultType.DataUrl, // Base64 para offline-first
        source:
          source === 'gallery' ? CameraSource.Photos : CameraSource.Camera,
        saveToGallery: false,
      });

      // La imagen viene como data URL (data:image/jpeg;base64,...)
      const imageData = image.dataUrl
        ? await this.imageService.optimizeDataUrl(image.dataUrl)
        : undefined;

      if (!imageData) {
        await this.showToast('No se pudo capturar la imagen', 'danger');
        return;
      }

      // Asignar la imagen al resultado según el tipo
      if (tipo === 'inicial') {
        resultado.registro_fotografico_inicial = imageData;
        this.markUnsavedChanges();
        await this.showToast('Foto inicial capturada', 'success');
      } else {
        // En el formulario, la foto final la toma el inspector para cerrar el hallazgo en el momento.
        // El responsable sube la suya desde "Mis inspecciones".
        resultado.registro_fotografico_final = imageData;
        resultado.foto_final_estado = undefined;
        this.markUnsavedChanges();
        await this.showToast('Foto final capturada', 'success');
      }
    } catch (error: any) {
      console.error('Error al capturar foto:', error);

      // Manejar errores específicos
      if (error.message && error.message.includes('User cancelled')) {
        await this.showToast('Captura de foto cancelada', 'warning');
      } else if (error.message && error.message.includes('permission')) {
        await this.showToast('Permiso de cámara denegado', 'danger');
      } else {
        await this.showToast('Error al capturar foto', 'danger');
      }
    }
  }

  getRiesgoColor(nivel: NivelRiesgo): string {
    switch (nivel) {
      case 'Alto':
        return 'danger';
      case 'Medio':
        return 'warning';
      case 'Bajo':
        return 'success';
      default:
        return 'medium';
    }
  }

  /**
   * Obtener el plazo máximo según nivel de riesgo
   */
  getPlazoTexto(nivel: NivelRiesgo): string {
    switch (nivel) {
      case 'Alto':
        return '0-48 hrs';
      case 'Medio':
        return '0-7 días';
      case 'Bajo':
        return '0-15 días';
      default:
        return '';
    }
  }

  /** La fecha límite la escribe el inspector; el plazo por nivel de riesgo es solo una guía. */
  onNivelRiesgoChange(_resultado: ResultadoInspeccion): void {
    this.markUnsavedChanges();
  }

  /**
   * Cerrado en el momento: pide la foto final (la toma el inspector). Si vuelve a Abierto, se
   * descarta la foto que se había tomado en este formulario.
   */
  async onEstadoChange(resultado: ResultadoInspeccion): Promise<void> {
    this.markUnsavedChanges();
    if (resultado.estado === 'Cerrado' && !resultado.registro_fotografico_final) {
      await this.openPhotoSourceModal(resultado, 'final');
    } else if (resultado.estado === 'Abierto' && resultado.registro_fotografico_final?.startsWith('data:')) {
      resultado.registro_fotografico_final = undefined;
    }
  }

  /** Abierto con la fecha límite pasada se muestra como Vencido. */
  estadoDe(resultado: ResultadoInspeccion): string {
    return estadoVisible(resultado);
  }

  colorDe(resultado: ResultadoInspeccion): string {
    return colorEstado(estadoVisible(resultado));
  }

  /** Cerrado en el servidor: solo el administrador lo modifica (o lo reabre). */
  hallazgoBloqueado(resultado: ResultadoInspeccion): boolean {
    return !this.authService.isAdmin() && this.cerradosEnServidor.has(resultado.local_id);
  }

  /** Todos sus hallazgos están cerrados: ya no se edita (salvo el administrador). */
  get inspeccionCerrada(): boolean {
    return (
      this.isEditMode &&
      !this.authService.isAdmin() &&
      this.resultados.length > 0 &&
      this.resultados.every((r) => this.cerradosEnServidor.has(r.local_id))
    );
  }

  private bloquearFormulario(): void {
    this.inspeccionForm.disable({ emitEvent: false });
  }

  /** Mensaje si algún hallazgo no cumple las reglas de estado, o null si está bien. */
  private errorDeHallazgos(): string | null {
    for (let i = 0; i < this.resultados.length; i++) {
      const r = this.resultados[i];
      if (this.hallazgoBloqueado(r)) continue;
      if (r.estado === 'Cerrado' && !r.registro_fotografico_final) {
        return `El hallazgo #${i + 1} está Cerrado: toma la foto final (levantamiento).`;
      }
      if (r.estado === 'Abierto' && !soloFecha(r.fecha_limite)) {
        return `Indica la fecha límite del hallazgo #${i + 1}.`;
      }
    }
    return null;
  }

  onFechaLimiteChange(resultado: ResultadoInspeccion): void {
    resultado.fecha_limite = soloFecha(resultado.fecha_limite);
    this.markUnsavedChanges();
  }

  /**
   * Cambia el correo del responsable (necesita conexión). Si el correo lo usa otra persona (correo
   * compartido), al confirmar pasa a esta y la otra deja de recibir avisos.
   */
  async editarCorreoResponsable(resultado: ResultadoInspeccion, evento?: Event): Promise<void> {
    evento?.stopPropagation();
    const persona = resultado.responsable;
    if (!persona?.id) return;
    if (!this.isOnline) {
      await this.showToast('Necesitas conexión para cambiar el correo', 'warning');
      return;
    }
    const alerta = await this.alertController.create({
      header: 'Correo para avisos',
      subHeader: this.getNombrePersonal(persona),
      message: 'A este correo llegarán los avisos de sus hallazgos.',
      inputs: [{ name: 'correo', type: 'email', placeholder: 'correo@empresa.com', value: persona.correo_empresa ?? '' }],
      buttons: [
        { text: 'Cancelar', role: 'cancel' },
        { text: 'Guardar', role: 'confirm' },
      ],
    });
    await alerta.present();
    const { role, data } = await alerta.onDidDismiss();
    const correo = (data?.values?.correo ?? '').trim();
    if (role !== 'confirm' || !correo) return;
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(correo)) {
      await this.showToast('Ingresa un correo válido', 'warning');
      return;
    }
    await this.guardarCorreo(persona, correo, false);
  }

  private async guardarCorreo(persona: Personal, correo: string, forzar: boolean): Promise<void> {
    const loading = await this.loadingController.create({ message: 'Guardando correo...' });
    await loading.present();
    try {
      const r: any = await this.personalService.asegurarAccesoSistema(persona.id!, correo, forzar);
      persona.correo_empresa = correo;
      await this.databaseService.personal.update(persona.id!, { correo_empresa: correo } as any);
      for (const otro of r?.data?.correo_liberado_en ?? []) {
        await this.databaseService.personal.update(otro, { correo_empresa: undefined } as any);
      }
      await loading.dismiss();
      await this.showToast(r?.message || 'Correo actualizado', 'success');
    } catch (error: any) {
      await loading.dismiss();
      if (error?.status === 409 && error?.error?.error_code === 'CORREO_EN_USO') {
        const actual = error.error?.data?.usuario_existente?.personal_actual ?? 'otra persona';
        const confirmar = await this.alertController.create({
          header: 'Correo compartido',
          message: `"${correo}" ya está asignado a ${actual}. Si continúas, el correo pasará a ${this.getNombrePersonal(persona)} y ${actual} dejará de recibir los avisos.`,
          buttons: [
            { text: 'Cancelar', role: 'cancel' },
            { text: 'Reasignar', role: 'confirm' },
          ],
        });
        await confirmar.present();
        if ((await confirmar.onDidDismiss()).role === 'confirm') await this.guardarCorreo(persona, correo, true);
        return;
      }
      await this.showToast(error?.message || 'No se pudo guardar el correo', 'danger');
    }
  }

  getEstadoColor(estado: EstadoResultado): string {
    return colorEstado(estado);
  }

  getNombrePersonal(personal: Personal | undefined): string {
    if (!personal) return '';
    return `${personal.nombres} ${personal.apellido_paterno || ''} ${
      personal.apellido_materno || ''
    }`.trim();
  }

  async seleccionarResponsable(resultadoIndex: number) {
    if (!this.inspeccionForm.get('empresa_id')?.value) {
      await this.showToast('Primero selecciona una empresa', 'warning');
      return;
    }

    const modal = await this.modalController.create({
      component: InspectorSelectionModalComponent,
      componentProps: {
        personalList: this.personalList,
        inspectoresSeleccionados: this.resultados[resultadoIndex].responsable
          ? [this.resultados[resultadoIndex].responsable!]
          : [],
        filtrarSoloInspectores: false, // Mostrar todo el personal
        // También busca en el directorio de la empresa y permite registrar a quien falte.
        buscarEnDirectorio: true,
        empresaId: this.inspeccionForm.get('empresa_id')?.value ?? null,
        seleccionUnica: true, // Solo puede seleccionar un responsable
      },
    });

    await modal.present();
    const { data } = await modal.onWillDismiss();

    if (data && data.inspectores && data.inspectores.length > 0) {
      // Actualizar el responsable
      const nuevoResponsable = data.inspectores[0];
      this.resultados[resultadoIndex].responsable = nuevoResponsable;
      this.resultados[resultadoIndex].responsable_id = nuevoResponsable.id;
      // El área del hallazgo es la del responsable (se puede cambiar).
      if (nuevoResponsable.area_id) this.resultados[resultadoIndex].area_id = nuevoResponsable.area_id;
      // Forzar detección de cambios reasignando el array
      this.resultados = [...this.resultados];
      this.markUnsavedChanges();
    } else if (data && data.inspectores && data.inspectores.length === 0) {
      // Si deseleccionó todo, limpiar el responsable
      this.resultados[resultadoIndex].responsable = undefined;
      this.resultados[resultadoIndex].responsable_id = undefined;
      this.resultados = [...this.resultados];
      this.markUnsavedChanges();
    }
  }

  get esInspector(): boolean {
    // Verificar si el usuario actual está en la lista de inspectores seleccionados
    const currentUser = this.authService.currentUserValue;
    if (!currentUser) return false;

    return this.inspectoresSeleccionados.some(
      (inspector) => inspector.id === currentUser.personal_id,
    );
  }

  puedeSubirFotoFinal(resultado: ResultadoInspeccion): boolean {
    return !this.hallazgoBloqueado(resultado) && resultado.estado === 'Cerrado';
  }

  async aprobarFoto(
    resultado: ResultadoInspeccion,
    tipo: 'inicial' | 'final',
    accion: 'aprobar' | 'rechazar',
  ) {
    if (!this.isOnline) {
      await this.showToast(
        'Debes estar conectado para aprobar fotos',
        'warning',
      );
      return;
    }

    if (!resultado.id) {
      await this.showToast('La inspección debe estar guardada', 'warning');
      return;
    }

    // Pedir comentario opcional
    const alert = await this.loadingController.create({
      message:
        accion === 'aprobar' ? 'Aprobando foto...' : 'Rechazando foto...',
    });
    await alert.present();

    try {
      let response: any;

      if (tipo === 'inicial') {
        response = await this.apiService.post(
          `/resultados/${resultado.id}/foto-inicial/aprobar`,
          { accion, comentario: '' },
        );
      } else {
        response = await this.apiService.post(
          `/resultados/${resultado.id}/foto-final/aprobar`,
          { accion, comentario: '' },
        );
      }

      await alert.dismiss();

      if (response.success) {
        // Actualizar el estado local en memoria
        const currentUser = this.authService.currentUserValue;

        if (tipo === 'inicial') {
          resultado.foto_inicial_estado =
            accion === 'aprobar' ? 'aprobada' : 'rechazada';
          if (accion === 'aprobar' && currentUser) {
            resultado.foto_inicial_aprobada_at = new Date().toISOString();
            resultado.foto_inicial_aprobador_id = currentUser.personal_id;
          }
        } else {
          resultado.foto_final_estado =
            accion === 'aprobar' ? 'aprobada' : 'rechazada';
          if (accion === 'aprobar' && currentUser) {
            resultado.foto_final_aprobada_at = new Date().toISOString();
            resultado.foto_final_aprobador_id = currentUser.personal_id;
          }
          if (accion === 'aprobar') {
            // Aprobada la foto, el hallazgo queda Cerrado.
            resultado.estado = 'Cerrado';
            resultado.fecha_cierre = hoyLima();
            this.cerradosEnServidor.add(resultado.local_id);
          }
        }

        // Sincronizar la inspección completa desde el servidor a IndexedDB
        // Esto asegura que tengamos los datos del aprobador y demás info actualizada
        try {
          if (this.inspeccionOriginal?.id) {
            await this.syncService.syncInspeccionFromServer(
              this.inspeccionOriginal.id,
            );
            console.log(
              'Inspección sincronizada desde servidor:',
              this.inspeccionOriginal.id,
            );
          }
        } catch (syncError) {
          console.error('Error al sincronizar desde servidor:', syncError);
          // Si falla la sincronización completa, al menos guardamos el resultado local
          try {
            await this.databaseService.updateResultado(resultado);
            console.log(
              'Resultado actualizado localmente en IndexedDB:',
              resultado.id,
            );
          } catch (dbError) {
            console.error('Error al actualizar IndexedDB:', dbError);
          }
        }

        await this.showToast(response.message, 'success');
      } else {
        await this.showToast('Error al procesar la foto', 'danger');
      }
    } catch (error) {
      console.error('Error al aprobar foto:', error);
      await alert.dismiss();
      await this.showToast('Error al procesar la foto', 'danger');
    }
  }

  verFoto(fotoUrl: string) {
    // Abrir modal o ventana para ver la foto en grande
    // Por ahora solo mostramos un toast
    this.showToast('Visualizando foto', 'primary');
  }

  getEstadoFotoColor(estado: string): string {
    switch (estado) {
      case 'aprobada':
        return 'success';
      case 'rechazada':
        return 'danger';
      case 'pendiente':
      default:
        return 'warning';
    }
  }

  getEstadoFotoIcon(estado: string): string {
    switch (estado) {
      case 'aprobada':
        return 'checkmark-circle';
      case 'rechazada':
        return 'close-circle';
      case 'pendiente':
      default:
        return 'time';
    }
  }

  getEstadoFotoText(estado: string): string {
    switch (estado) {
      case 'aprobada':
        return 'Aprobada';
      case 'rechazada':
        return 'Rechazada';
      case 'pendiente':
      default:
        return 'Pendiente';
    }
  }

  private async showToast(message: string, color: string = 'dark') {
    const toast = await this.toastController.create({
      message,
      duration: 3000,
      position: 'bottom',
      color,
    });
    await toast.present();
  }

}

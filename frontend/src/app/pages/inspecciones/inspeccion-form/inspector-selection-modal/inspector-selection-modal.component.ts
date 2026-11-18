import { Component, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  ModalController,
  AlertController,
  LoadingController,
  ToastController,
  IonHeader,
  IonToolbar,
  IonTitle,
  IonButtons,
  IonButton,
  IonIcon,
  IonSearchbar,
  IonChip,
  IonLabel,
  IonContent,
  IonList,
  IonItem,
  IonCheckbox,
  IonText,
  IonInfiniteScroll,
  IonInfiniteScrollContent,
  IonFooter,
  IonNote,
} from '@ionic/angular/standalone';
import { Personal } from '../../../../models/catalogo.model';
import {
  PersonalService,
  ValidacionPersonalResponse,
  AsegurarAccesoResponse,
} from '../../../../services/personal.service';
import { NetworkService } from '../../../../services/network.service';
import {
  DirectorioService,
  normalizarBusqueda,
  PersonaDirectorio,
} from '../../../../services/directorio.service';
import { StorageService } from '../../../../services/storage.service';
import { AuthService } from '../../../../services/auth.service';
import { addIcons } from 'ionicons';
import {
  closeOutline,
  mailOutline,
  mail,
  warningOutline,
  cloudOfflineOutline,
  checkmarkCircleOutline,
  addCircleOutline,
  personAddOutline,
} from 'ionicons/icons';

/** Permisos con los que el servidor deja registrar a alguien del directorio desde una inspección. */
const PERMISOS_REGISTRAR = ['personal.create', 'inspecciones.create', 'inspecciones.update'];

@Component({
  selector: 'app-inspector-selection-modal',
  templateUrl: './inspector-selection-modal.component.html',
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [
    CommonModule,
    FormsModule,
    IonHeader,
    IonToolbar,
    IonTitle,
    IonButtons,
    IonButton,
    IonIcon,
    IonSearchbar,
    IonChip,
    IonLabel,
    IonContent,
    IonList,
    IonItem,
    IonCheckbox,
    IonText,
    IonInfiniteScroll,
    IonInfiniteScrollContent,
    IonFooter,
    IonNote,
  ],
})
export class InspectorSelectionModalComponent implements OnInit {
  personalList: Personal[] = [];
  inspectoresSeleccionados: Personal[] = [];
  filtrarSoloInspectores: boolean = true;
  validarCorreoUsuario: boolean = true; // Activar validación de correo y usuario
  seleccionUnica: boolean = false; // Modo de selección única (solo un elemento)
  /** Responsable, visores y responsables de levantamiento: también busca en el directorio de la empresa. */
  buscarEnDirectorio = false;
  /** Empresa de la inspección: con ella se registra a quien se agregue desde el directorio. */
  empresaId: number | null = null;

  searchTerm = '';
  personalFiltrado: Personal[] = [];
  personalMostrado: Personal[] = [];
  itemsPorPagina = 20;
  isOnline = false;

  // Resultados del directorio que aún no están registrados en la app
  directorioResultados: PersonaDirectorio[] = [];
  directorioOrigen: 'api' | 'local' | 'ninguno' = 'ninguno';
  directorioMensaje = '';
  buscandoDirectorio = false;
  registrando: string | null = null; // documento que se está registrando
  puedeRegistrar = false;
  private turnoDirectorio = 0;

  constructor(
    private modalController: ModalController,
    private alertController: AlertController,
    private loadingController: LoadingController,
    private toastController: ToastController,
    private personalService: PersonalService,
    private networkService: NetworkService,
    private directorioService: DirectorioService,
    private storageService: StorageService,
    private authService: AuthService,
  ) {
    // Registrar iconos usados en el template
    addIcons({
      'close-outline': closeOutline,
      'mail-outline': mailOutline,
      mail: mail,
      'warning-outline': warningOutline,
      'cloud-offline-outline': cloudOfflineOutline,
      'checkmark-circle-outline': checkmarkCircleOutline,
      'add-circle-outline': addCircleOutline,
      'person-add-outline': personAddOutline,
    });
  }

  ngOnInit() {
    this.puedeRegistrar = PERMISOS_REGISTRAR.some((p) => this.authService.hasPermission(p));
    // Verificar conectividad
    this.networkService.isOnline$.subscribe((status) => {
      this.isOnline = status;
    });

    // Filtrar solo personal que sea inspector si está habilitado
    if (this.filtrarSoloInspectores) {
      this.personalList = this.personalList.filter((p) => p.inspector === true);
    }
    this.personalFiltrado = [...this.personalList];
    this.ordenarPorSeleccionados();
    this.cargarMasPersonal();
  }

  filterPersonal() {
    const term = (this.searchTerm || '').toLowerCase().trim();

    // Normalizar texto: quitar acentos y signos, pasar a minúsculas
    const normalize = (s: string | undefined | null) =>
      (s || '')
        .toString()
        .normalize('NFD')
        .replace(/\p{Diacritic}/gu, '')
        .replace(/[^a-z0-9\s]/gi, '')
        .toLowerCase()
        .replace(/\s+/g, ' ')
        .trim();

    if (!term) {
      this.personalFiltrado = [...this.personalList];
    } else {
      // Tokenizar término de búsqueda (AND search)
      const tokens = normalize(term)
        .split(' ')
        .filter((t) => t.length > 0);

      this.personalFiltrado = this.personalList.filter((p) => {
        // Construir campo searchable con nombre, apellidos, dni y correo
        const searchable = [
          p.nombres,
          p.apellido_paterno,
          p.apellido_materno,
          p.dni,
          p.correo_empresa,
        ]
          .map((x) => normalize(x))
          .join(' ');

        // Todos los tokens deben existir en el campo searchable (orden independiente)
        return tokens.every((t) => searchable.includes(t));
      });
    }

    // Ordenar para mostrar seleccionados primero
    this.ordenarPorSeleccionados();

    // Reiniciar la lista mostrada
    this.personalMostrado = [];
    this.cargarMasPersonal();
    void this.buscarDirectorio();
  }

  /** Clave de documento: sin espacios ni ceros a la izquierda (igual que el servidor). */
  private claveDocumento(documento: string | null | undefined): string {
    return normalizarBusqueda(documento).replace(/ /g, '').replace(/^0+/, '');
  }

  /**
   * Busca el mismo texto en el directorio y deja solo a quienes no están registrados en la app
   * (mismo DNI). Solo cuenta la última búsqueda, aunque las respuestas lleguen desordenadas.
   */
  private async buscarDirectorio(): Promise<void> {
    const turno = ++this.turnoDirectorio;
    if (!this.buscarEnDirectorio || normalizarBusqueda(this.searchTerm).length < 2) {
      this.directorioResultados = [];
      this.directorioMensaje = '';
      this.buscandoDirectorio = false;
      return;
    }
    this.buscandoDirectorio = true;
    const r = await this.directorioService.buscar(this.searchTerm, 15);
    if (turno !== this.turnoDirectorio) return;
    const registrados = new Set(this.personalList.map((p) => this.claveDocumento(p.dni)).filter(Boolean));
    this.directorioResultados = r.personas.filter((p) => !registrados.has(this.claveDocumento(p.documento)));
    this.directorioOrigen = r.origen;
    this.directorioMensaje = r.mensaje ?? '';
    this.buscandoDirectorio = false;
  }

  nombreDirectorio(p: PersonaDirectorio): string {
    return [p.nombres, p.apellido_paterno, p.apellido_materno].filter(Boolean).join(' ');
  }

  detalleDirectorio(p: PersonaDirectorio): string {
    return [`DNI ${p.documento}`, p.puesto, p.area, p.sede].filter(Boolean).join(' · ');
  }

  /**
   * Registra en la app a una persona del directorio (con su cargo, área y sede, que se crean si no
   * existen) y la deja seleccionada. Necesita conexión.
   */
  async agregarDelDirectorio(p: PersonaDirectorio): Promise<void> {
    if (this.registrando) return;
    if (!this.isOnline) {
      await this.showToast('Necesitas conexión para registrar a una persona nueva.', 'warning');
      return;
    }
    if (!this.puedeRegistrar) {
      await this.showToast('No tienes permiso para registrar personal. Pídeselo a un administrador.', 'warning');
      return;
    }

    const alerta = await this.alertController.create({
      header: 'Registrar en la app',
      subHeader: this.nombreDirectorio(p),
      message:
        `${this.detalleDirectorio(p)}. ` +
        'Se registrará con los datos del directorio; si su cargo, área o sede no existen, se crearán.',
      buttons: [
        { text: 'Cancelar', role: 'cancel' },
        { text: this.seleccionUnica ? 'Registrar y elegir' : 'Registrar y seleccionar', role: 'confirm' },
      ],
    });
    await alerta.present();
    if ((await alerta.onDidDismiss()).role !== 'confirm') return;

    this.registrando = p.documento;
    try {
      const r = await this.directorioService.registrar(p.documento, this.empresaId);
      const personal = r.personal as Personal;

      // Guardar en el dispositivo: la persona y lo que se haya creado en los catálogos.
      await this.storageService.savePersonal([personal]);
      const tablas = { sede: 'fundos', cargo: 'cargos', area: 'areas' } as const;
      for (const k of ['sede', 'cargo', 'area'] as const) {
        const dato = r.catalogos?.[k];
        if (dato?.item && dato.id != null) await this.storageService.guardarEnCatalogo(tablas[k], dato.item);
      }

      // personalList es la misma lista del formulario: así aparece también en los otros selectores.
      const i = this.personalList.findIndex((x) => x.id === personal.id);
      if (i >= 0) this.personalList[i] = personal;
      else this.personalList.push(personal);
      this.directorioResultados = this.directorioResultados.filter((x) => x.documento !== p.documento);

      if (!this.isInspectorSeleccionado(personal.id)) this.toggleInspector(personal);
      this.filterPersonal();
      await this.showToast(
        r.estado === 'existente'
          ? `${this.getNombreCompleto(personal)} ya estaba registrado y quedó seleccionado.`
          : `${this.getNombreCompleto(personal)} registrado y seleccionado.`,
        'success',
      );
      // Responsable (uno solo): se confirma enseguida.
      if (this.seleccionUnica) await this.confirmar();
    } catch (error: any) {
      const mensaje =
        error?.error?.message ||
        error?.error?.errors?.empresa_id?.[0] ||
        'No se pudo registrar a la persona. Inténtalo de nuevo.';
      await this.showToast(mensaje, 'danger');
    } finally {
      this.registrando = null;
    }
  }

  ordenarPorSeleccionados() {
    this.personalFiltrado.sort((a, b) => {
      const aSeleccionado = this.isInspectorSeleccionado(a.id);
      const bSeleccionado = this.isInspectorSeleccionado(b.id);

      // Primero ordenar por selección
      if (aSeleccionado && !bSeleccionado) return -1;
      if (!aSeleccionado && bSeleccionado) return 1;

      // Si ambos tienen el mismo estado de selección, ordenar alfabéticamente
      const nombreA = this.getNombreCompleto(a).toLowerCase();
      const nombreB = this.getNombreCompleto(b).toLowerCase();
      return nombreA.localeCompare(nombreB);
    });
  }

  cargarMasPersonal() {
    const inicio = this.personalMostrado.length;
    const fin = inicio + this.itemsPorPagina;
    const nuevoPersonal = this.personalFiltrado.slice(inicio, fin);
    this.personalMostrado.push(...nuevoPersonal);
  }

  onIonInfinite(event: any) {
    this.cargarMasPersonal();
    setTimeout(() => {
      event.target.complete();
    }, 300);
  }

  isInspectorSeleccionado(personalId: number | undefined): boolean {
    if (!personalId) return false;
    return this.inspectoresSeleccionados.some((p) => p.id === personalId);
  }

  toggleInspector(personal: Personal) {
    if (!personal.id) return;

    const index = this.inspectoresSeleccionados.findIndex(
      (p) => p.id === personal.id,
    );

    if (index > -1) {
      // Si ya está seleccionado, deseleccionar
      this.inspectoresSeleccionados.splice(index, 1);
    } else {
      if (this.seleccionUnica) {
        // En modo selección única, reemplazar la selección
        this.inspectoresSeleccionados = [personal];
      } else {
        // En modo múltiple, agregar a la lista
        this.inspectoresSeleccionados.push(personal);
      }
    }

    // Reordenar para mantener seleccionados al inicio
    this.ordenarPorSeleccionados();
    this.personalMostrado = [];
    this.cargarMasPersonal();
  }

  getNombreCompleto(personal: Personal): string {
    const partes = [
      personal.nombres,
      personal.apellido_paterno,
      personal.apellido_materno,
    ].filter((p) => p);
    return partes.join(' ');
  }

  async confirmar() {
    // Si no hay validación activa o está offline, confirmar directamente
    if (!this.validarCorreoUsuario || !this.isOnline) {
      this.modalController.dismiss({
        inspectores: this.inspectoresSeleccionados,
      });
      return;
    }

    // Validar cada personal seleccionado
    const loading = await this.loadingController.create({
      message: 'Validando acceso al sistema...',
    });
    await loading.present();

    try {
      const personalSinAcceso: Personal[] = [];

      for (const personal of this.inspectoresSeleccionados) {
        if (!personal.id) continue;

        try {
          const validacion = await this.personalService.validarParaNotificacion(
            personal.id,
          );

          if (!validacion.data.tiene_correo || !validacion.data.tiene_usuario) {
            personalSinAcceso.push(personal);
          }
        } catch (error) {
          console.error('Error validando personal:', personal.id, error);
          // Si hay error de validación, agregar a la lista para revisión
          personalSinAcceso.push(personal);
        }
      }

      await loading.dismiss();

      if (personalSinAcceso.length > 0) {
        // Mostrar modal para solicitar correo y crear usuario
        await this.solicitarCorreoParaPersonal(personalSinAcceso);
      } else {
        // Todos tienen acceso, confirmar
        this.modalController.dismiss({
          inspectores: this.inspectoresSeleccionados,
        });
      }
    } catch (error) {
      await loading.dismiss();
      console.error('Error en validación:', error);
      await this.showToast(
        'Error al validar acceso, se continuará sin validación',
        'warning',
      );
      this.modalController.dismiss({
        inspectores: this.inspectoresSeleccionados,
      });
    }
  }

  async solicitarCorreoParaPersonal(personalSinAcceso: Personal[]) {
    for (const personal of personalSinAcceso) {
      const nombreCompleto = this.getNombreCompleto(personal);

      // Determinar mensaje según si falta correo o usuario
      let mensaje = `"${nombreCompleto}" necesita acceso al sistema para recibir notificaciones.`;
      if (!personal.correo_empresa) {
        mensaje += '\n\nPor favor, ingrese su correo empresarial:';
      } else {
        mensaje += `\n\nCorreo actual: ${personal.correo_empresa}\n\nSe creará un usuario con este correo.`;
      }

      const alert = await this.alertController.create({
        header: 'Configurar Acceso',
        subHeader: nombreCompleto,
        message: mensaje,
        inputs: [
          {
            name: 'correo',
            type: 'email',
            placeholder: 'correo@empresa.com',
            value: personal.correo_empresa || '',
          },
        ],
        buttons: [
          {
            text: 'Omitir',
            role: 'cancel',
            handler: () => {
              // Quitar de la lista de seleccionados
              const index = this.inspectoresSeleccionados.findIndex(
                (p) => p.id === personal.id,
              );
              if (index > -1) {
                this.inspectoresSeleccionados.splice(index, 1);
              }
            },
          },
          {
            text: 'Confirmar',
            handler: async (data) => {
              if (!data.correo || !this.validarFormatoCorreo(data.correo)) {
                await this.showToast('Ingrese un correo válido', 'warning');
                return false; // No cerrar el alert
              }

              const resultado = await this.asegurarAccesoPersonal(
                personal,
                data.correo,
              );
              if (!resultado) {
                return false; // No cerrar si hay error
              }
              return true;
            },
          },
        ],
        backdropDismiss: false,
      });

      await alert.present();
      await alert.onDidDismiss();
    }

    // Después de procesar todos, confirmar con los que quedaron
    if (this.inspectoresSeleccionados.length > 0) {
      this.modalController.dismiss({
        inspectores: this.inspectoresSeleccionados,
      });
    } else {
      await this.showToast('No se seleccionó ningún personal', 'warning');
    }
  }

  async asegurarAccesoPersonal(
    personal: Personal,
    correo: string,
  ): Promise<boolean> {
    const loading = await this.loadingController.create({
      message: 'Configurando acceso...',
    });
    await loading.present();

    try {
      const response = await this.personalService.asegurarAccesoSistema(
        personal.id!,
        correo,
        false,
      );

      await loading.dismiss();

      if (response.success) {
        // Actualizar el correo en el objeto local
        personal.correo_empresa = correo;
        await this.showToast(response.message, 'success');
        return true;
      } else {
        await this.showToast(
          response.message || 'Error al configurar acceso',
          'danger',
        );
        return false;
      }
    } catch (error: any) {
      await loading.dismiss();

      // Verificar si es un conflicto de correo
      if (error.status === 409 || error.error?.error_code === 'CORREO_EN_USO') {
        const conflicto = error.error?.data;
        return await this.manejarConflictoCorreo(personal, correo, conflicto);
      }

      console.error('Error asegurando acceso:', error);
      await this.showToast(
        'Error al configurar acceso: ' + (error.message || 'Error desconocido'),
        'danger',
      );
      return false;
    }
  }

  async manejarConflictoCorreo(
    personal: Personal,
    correo: string,
    conflicto: any,
  ): Promise<boolean> {
    const nombreNuevo = this.getNombreCompleto(personal);
    const nombreActual =
      conflicto?.usuario_existente?.personal_actual || 'otro personal';

    const alert = await this.alertController.create({
      header: 'Correo ya en uso',
      message: `El correo "${correo}" ya está asignado a "${nombreActual}".\n\n¿Desea reasignar este usuario a "${nombreNuevo}"?`,
      buttons: [
        {
          text: 'Cancelar',
          role: 'cancel',
          handler: () => false,
        },
        {
          text: 'Usar otro correo',
          handler: async () => {
            // Mostrar nuevo alert para ingresar otro correo
            const nuevoCorreoAlert = await this.alertController.create({
              header: 'Ingresar otro correo',
              inputs: [
                {
                  name: 'correo',
                  type: 'email',
                  placeholder: 'correo@empresa.com',
                },
              ],
              buttons: [
                { text: 'Cancelar', role: 'cancel' },
                {
                  text: 'Confirmar',
                  handler: async (data) => {
                    if (data.correo && this.validarFormatoCorreo(data.correo)) {
                      return await this.asegurarAccesoPersonal(
                        personal,
                        data.correo,
                      );
                    }
                    await this.showToast('Correo inválido', 'warning');
                    return false;
                  },
                },
              ],
            });
            await nuevoCorreoAlert.present();
          },
        },
        {
          text: 'Reasignar usuario',
          handler: async () => {
            // Forzar reasignación
            const loading = await this.loadingController.create({
              message: 'Reasignando usuario...',
            });
            await loading.present();

            try {
              const response = await this.personalService.asegurarAccesoSistema(
                personal.id!,
                correo,
                true, // Forzar reasignación
              );

              await loading.dismiss();

              if (response.success) {
                personal.correo_empresa = correo;
                await this.showToast(
                  'Usuario reasignado exitosamente',
                  'success',
                );
                return true;
              } else {
                await this.showToast(
                  response.message || 'Error al reasignar',
                  'danger',
                );
                return false;
              }
            } catch (err: any) {
              await loading.dismiss();
              await this.showToast('Error al reasignar usuario', 'danger');
              return false;
            }
          },
        },
      ],
      backdropDismiss: false,
    });

    await alert.present();
    const result = await alert.onDidDismiss();
    return result.role !== 'cancel';
  }

  validarFormatoCorreo(correo: string): boolean {
    const regex = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
    return regex.test(correo);
  }

  async showToast(message: string, color: string = 'dark') {
    const toast = await this.toastController.create({
      message,
      duration: 3000,
      position: 'bottom',
      color,
    });
    await toast.present();
  }

  dismiss() {
    this.modalController.dismiss();
  }
}

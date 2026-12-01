import { Injectable } from '@angular/core';
import { AlertController, LoadingController, ToastController } from '@ionic/angular/standalone';
import { Personal } from '../models';
import { DatabaseService } from './database.service';
import { NetworkService } from './network.service';
import { PersonalService } from './personal.service';

/** Dominio de los correos corporativos (escribir solo el usuario completa este dominio). */
export const DOMINIO_CORPORATIVO = 'movitecnica.com.pe';

const CLAVE_PENDIENTES = 'correos_personal_pendientes';

export function esCorporativo(correo?: string | null): boolean {
  return !!correo && correo.trim().toLowerCase().endsWith('@' + DOMINIO_CORPORATIVO);
}

/** «juan.perez» → «juan.perez@movitecnica.com.pe»; con @ se deja tal cual (en minúsculas). */
export function completarCorreo(texto: string): string {
  const t = (texto || '').trim().toLowerCase();
  if (!t) return '';
  if (!t.includes('@')) return `${t}@${DOMINIO_CORPORATIVO}`;
  if (t.endsWith('@')) return t + DOMINIO_CORPORATIVO;
  return t;
}

/** Filtro por correo: corporativo (@movitecnica.com.pe), de otro dominio o sin correo. */
export type FiltroCorreo = 'todos' | 'corporativo' | 'otro' | 'sin';

export function cumpleFiltroCorreo(correo: string | null | undefined, filtro: FiltroCorreo): boolean {
  if (filtro === 'todos') return true;
  if (!correo) return filtro === 'sin';
  return filtro === (esCorporativo(correo) ? 'corporativo' : 'otro');
}

function leerPendientes(): Record<string, string> {
  try {
    return JSON.parse(localStorage.getItem(CLAVE_PENDIENTES) ?? '{}') ?? {};
  } catch {
    return {};
  }
}

function escribirPendientes(p: Record<string, string>): void {
  try {
    localStorage.setItem(CLAVE_PENDIENTES, JSON.stringify(p));
  } catch {
    /* sin almacenamiento */
  }
}

/** Correos escritos sin conexión de las personas indicadas, para enviarlos con la inspección. */
export function correosPendientesDe(personalIds: (number | null | undefined)[]): { personal_id: number; correo: string }[] {
  const pendientes = leerPendientes();
  return [...new Set(personalIds.filter((id): id is number => !!id))]
    .filter((id) => pendientes[String(id)])
    .map((id) => ({ personal_id: id, correo: pendientes[String(id)] }));
}

/** Tras sincronizar: ya se enviaron (los que no se pudieron aplicar vuelven como aviso del servidor). */
export function quitarCorreosPendientes(personalIds: number[]): void {
  if (personalIds.length === 0) return;
  const pendientes = leerPendientes();
  for (const id of personalIds) delete pendientes[String(id)];
  escribirPendientes(pendientes);
}

export type ResultadoCorreo = 'guardado' | 'pendiente' | 'omitido' | 'cancelado';

/**
 * Pide el correo de una persona (al elegirla en una inspección o con «Actualizar correo») y lo guarda
 * en su ficha y en su usuario. Reglas:
 * - Quien edita inspecciones puede registrar correos de cualquier dominio.
 * - Se sugiere el correo que ya tiene solo si es corporativo; si se escribe solo el nombre de
 *   usuario, se completa con @movitecnica.com.pe.
 * - Sin conexión: se guarda en el teléfono y viaja con la inspección; el servidor crea o vincula
 *   su usuario al sincronizar.
 */
@Injectable({ providedIn: 'root' })
export class CorreoPersonaService {
  constructor(
    private alert: AlertController,
    private loading: LoadingController,
    private toast: ToastController,
    private network: NetworkService,
    private personalService: PersonalService,
    private db: DatabaseService,
  ) {}

  /** Mensaje de error, o null si el correo se puede usar. */
  validar(correo: string): string | null {
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(correo)) return 'Ingresa un correo válido';
    return null;
  }

  async solicitar(persona: Personal, opciones: { titulo?: string; motivo?: string; permitirOmitir?: boolean } = {}): Promise<ResultadoCorreo> {
    const nombre = [persona.nombres, persona.apellido_paterno, persona.apellido_materno].filter((x) => x).join(' ');
    const sugerido = esCorporativo(persona.correo_empresa) ? persona.correo_empresa! : '';
    const ayuda = `Escribe su usuario (se completa con @${DOMINIO_CORPORATIVO}) o un correo completo de otro dominio.`;
    const sinConexion = this.network.isOnline ? '' : ' Sin conexión: se guardará al sincronizar.';

    for (;;) {
      const a = await this.alert.create({
        header: opciones.titulo ?? 'Correo para avisos',
        subHeader: nombre,
        message: (opciones.motivo ? opciones.motivo + ' ' : '') + ayuda + sinConexion,
        inputs: [{ name: 'correo', type: 'email', placeholder: `nombre.apellido@${DOMINIO_CORPORATIVO}`, value: sugerido }],
        buttons: [
          { text: opciones.permitirOmitir ? 'Omitir' : 'Cancelar', role: 'cancel' },
          { text: 'Guardar', role: 'confirm' },
        ],
        backdropDismiss: false,
      });
      await a.present();
      const { role, data } = await a.onDidDismiss();
      if (role !== 'confirm') return opciones.permitirOmitir ? 'omitido' : 'cancelado';
      const correo = completarCorreo(data?.values?.correo ?? '');
      const error = this.validar(correo);
      if (error) {
        await this.avisar(error, 'warning');
        continue;
      }
      if (!this.network.isOnline) {
        await this.guardarPendiente(persona, correo);
        return 'pendiente';
      }
      if (await this.guardar(persona, correo, false)) return 'guardado';
    }
  }

  /** En línea: ficha y usuario en el servidor. Pide confirmar si el correo es de otra persona vigente. */
  private async guardar(persona: Personal, correo: string, forzar: boolean): Promise<boolean> {
    const espera = await this.loading.create({ message: 'Guardando correo...' });
    await espera.present();
    try {
      const r: any = await this.personalService.asegurarAccesoSistema(persona.id!, correo, forzar);
      persona.correo_empresa = correo;
      await this.db.personal.update(persona.id!, { correo_empresa: correo } as any);
      for (const otro of r?.data?.correo_liberado_en ?? []) {
        await this.db.personal.update(otro, { correo_empresa: undefined } as any);
      }
      await espera.dismiss();
      await this.avisar(r?.message || 'Correo guardado', 'success');
      return true;
    } catch (error: any) {
      await espera.dismiss();
      if (error?.status === 409 && error?.error?.error_code === 'CORREO_EN_USO') {
        const actual = error.error?.data?.usuario_existente?.personal_actual ?? 'otra persona';
        const confirmar = await this.alert.create({
          header: 'Correo en uso',
          message: `«${correo}» es el usuario de ${actual}. Si esa persona dejó el puesto, al reasignarlo su usuario queda inactivo con su historial y se crea uno nuevo para esta persona.`,
          buttons: [
            { text: 'Cancelar', role: 'cancel' },
            { text: 'Reasignar', role: 'confirm' },
          ],
        });
        await confirmar.present();
        if ((await confirmar.onDidDismiss()).role === 'confirm') return this.guardar(persona, correo, true);
        return false;
      }
      await this.avisar(error?.error?.message || error?.message || 'No se pudo guardar el correo', 'danger');
      return false;
    }
  }

  // ------------------------------------------------- correos escritos sin conexión

  private async guardarPendiente(persona: Personal, correo: string): Promise<void> {
    const pendientes = leerPendientes();
    pendientes[String(persona.id)] = correo;
    escribirPendientes(pendientes);
    persona.correo_empresa = correo;
    await this.db.personal.update(persona.id!, { correo_empresa: correo } as any);
    await this.avisar('Correo guardado en el teléfono: se registrará al sincronizar.', 'medium');
  }

  private async avisar(message: string, color: string): Promise<void> {
    const t = await this.toast.create({ message, color, duration: 3500, position: 'bottom' });
    await t.present();
  }
}

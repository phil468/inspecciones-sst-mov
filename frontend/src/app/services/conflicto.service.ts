import { Injectable } from '@angular/core';
import { ApiService } from './api.service';
import { DatabaseService } from './database.service';
import { SyncService } from './sync.service';

/** Un campo que difiere entre la copia del dispositivo y la del servidor. */
export interface DiferenciaConflicto {
  seccion: string;
  campo: string;
  mio: string;
  servidor: string;
}

export interface ComparacionConflicto {
  numeroRegistro: string;
  servidorActualizado: string | null;
  diferencias: DiferenciaConflicto[];
}

const VACIO = '—';

const CAMPOS: [string, string, 'texto' | 'fecha' | 'fechaHora'][] = [
  ['numero_registro', 'N.º de registro', 'texto'],
  ['tipo_inspeccion', 'Tipo', 'texto'],
  ['tipo_inspeccion_otro', 'Tipo (otro)', 'texto'],
  ['vigencia_desde', 'Vigencia desde', 'fechaHora'],
  ['vigencia_hasta', 'Vigencia hasta', 'fechaHora'],
  ['fecha_hora_inspeccion', 'Fecha de inspección', 'fechaHora'],
  ['zona_inspeccionada', 'Zona inspeccionada', 'texto'],
  ['objetivo', 'Objetivo', 'texto'],
  ['comentario', 'Comentario', 'texto'],
  ['descripcion_causa', 'Descripción de la causa', 'texto'],
  ['conclusiones_recomendaciones', 'Conclusiones', 'texto'],
];

const CAMPOS_HALLAZGO: [string, string, 'texto' | 'fecha' | 'fechaHora'][] = [
  ['descripcion', 'Descripción', 'texto'],
  ['nivel_riesgo', 'Nivel de riesgo', 'texto'],
  ['estado', 'Estado', 'texto'],
  ['accion_tomar', 'Acción a tomar', 'texto'],
  ['comentarios', 'Comentarios', 'texto'],
  ['fecha_cierre', 'Fecha de cierre', 'fecha'],
];

/**
 * Compara la inspección en conflicto (lo que hay en este dispositivo) con la versión del
 * servidor, para que el usuario vea qué perdería con cada opción antes de decidir.
 */
@Injectable({ providedIn: 'root' })
export class ConflictoService {
  constructor(
    private apiService: ApiService,
    private databaseService: DatabaseService,
    private syncService: SyncService,
  ) {}

  async comparar(localId: string): Promise<ComparacionConflicto> {
    const local = await this.databaseService.inspecciones
      .where('local_id')
      .equals(localId)
      .first();
    if (!local) throw new Error('La inspección ya no está en este dispositivo.');

    const respuesta: any = await this.apiService.getInspeccionByLocalId(localId).toPromise();
    const servidor = respuesta?.data;
    if (!servidor) throw new Error('No se encontró la inspección en el servidor.');

    const mia: any = await this.syncService.prepararInspeccionParaSync(local);
    const nombres = await this.nombres();
    const diferencias: DiferenciaConflicto[] = [];
    const agregar = (seccion: string, campo: string, a: string, b: string) => {
      if (a !== b) diferencias.push({ seccion, campo, mio: a, servidor: b });
    };

    // Datos generales
    for (const [clave, etiqueta, tipo] of CAMPOS) {
      agregar('Datos generales', etiqueta, formato(mia[clave], tipo), formato(servidor[clave], tipo));
    }
    agregar('Datos generales', 'Sede', nombres.sede(mia.fundo_id), nombres.sede(servidor.fundo_id));
    agregar(
      'Datos generales',
      'Áreas',
      lista((mia.areas ?? []).map((a: any) => nombres.area(a.area_id))),
      lista((servidor.areas ?? []).map((a: any) => a.name ?? nombres.area(a.id))),
    );

    // Inspectores y firmas
    const inspectoresMios = new Map<number, any>((mia.inspectores ?? []).map((i: any) => [i.personal_id, i]));
    const inspectoresServidor = new Map<number, any>(
      (servidor.inspectores ?? []).map((i: any) => [i.id, i.pivot ?? {}]),
    );
    agregar(
      'Inspectores',
      'Inspectores asignados',
      lista([...inspectoresMios.keys()].map((id) => nombres.persona(id))),
      lista([...inspectoresServidor.keys()].map((id) => nombres.persona(id))),
    );
    for (const [id, mio] of inspectoresMios) {
      const otro = inspectoresServidor.get(id);
      if (!otro) continue;
      agregar('Inspectores', `Firma de ${nombres.persona(id)}`, firma(mio.firma_digital), firma(otro.firma_digital));
    }

    // Hallazgos, emparejados por su identificador
    const hallazgosServidor = new Map<string, any>((servidor.resultados ?? []).map((r: any) => [r.local_id, r]));
    const hallazgosMios = new Map<string, any>((mia.resultados ?? []).map((r: any) => [r.local_id, r]));
    let n = 0;
    for (const [lid, mio] of hallazgosMios) {
      n += 1;
      const seccion = `Hallazgo ${n}: ${recortar(mio.descripcion)}`;
      const otro = hallazgosServidor.get(lid);
      if (!otro) {
        agregar(seccion, 'Hallazgo', 'Existe', 'No existe (se agregó aquí o lo eliminaron en el servidor)');
        continue;
      }
      for (const [clave, etiqueta, tipo] of CAMPOS_HALLAZGO) {
        agregar(seccion, etiqueta, formato(mio[clave], tipo), formato(otro[clave], tipo));
      }
      agregar(seccion, 'Foto inicial', foto(mio.registro_fotografico_inicial), foto(otro.registro_fotografico_inicial));
      agregar(seccion, 'Foto final', foto(mio.registro_fotografico_final), foto(otro.registro_fotografico_final));
    }
    for (const [lid, otro] of hallazgosServidor) {
      if (hallazgosMios.has(lid)) continue;
      agregar(
        `Hallazgo: ${recortar(otro.descripcion)}`,
        'Hallazgo',
        'No existe (lo eliminaste aquí o lo agregaron en el servidor)',
        'Existe',
      );
    }

    return {
      numeroRegistro: local.numero_registro || servidor.numero_registro || 'la inspección',
      servidorActualizado: servidor.updated_at ? formato(servidor.updated_at, 'fechaHora') : null,
      diferencias,
    };
  }

  private async nombres() {
    const [personal, areas, sedes] = await Promise.all([
      this.databaseService.personal.toArray(),
      this.databaseService.areas.toArray(),
      this.databaseService.fundos.toArray(),
    ]);
    const porId = <T extends { id?: number }>(filas: T[]) => new Map(filas.map((f) => [f.id, f]));
    const p = porId(personal as any[]);
    const a = porId(areas as any[]);
    const s = porId(sedes as any[]);
    return {
      persona: (id: number) => (p.get(id) as any)?.name ?? `Persona ${id}`,
      area: (id: number) => (a.get(id) as any)?.name ?? `Área ${id}`,
      sede: (id: number | null | undefined) => (id ? ((s.get(id) as any)?.nombre ?? `Sede ${id}`) : VACIO),
    };
  }
}

function formato(valor: any, tipo: 'texto' | 'fecha' | 'fechaHora'): string {
  if (valor === null || valor === undefined || `${valor}`.trim() === '') return VACIO;
  if (tipo === 'texto') return `${valor}`.trim();
  const fecha = new Date(valor);
  if (isNaN(fecha.getTime())) return `${valor}`;
  return tipo === 'fecha'
    ? fecha.toLocaleDateString('es-PE', { timeZone: 'UTC' })
    : fecha.toLocaleString('es-PE', {
        day: '2-digit',
        month: '2-digit',
        year: 'numeric',
        hour: '2-digit',
        minute: '2-digit',
      });
}

function lista(valores: string[]): string {
  return valores.length === 0 ? VACIO : [...valores].sort((x, y) => x.localeCompare(y, 'es')).join(', ');
}

/** Las firmas y fotos son imágenes: solo se indica si hay una distinta, no su contenido. */
function firma(valor: any): string {
  return valor ? `Firmada (${huella(valor)})` : 'Sin firma';
}

function foto(valor: any): string {
  return valor ? `Con foto (${huella(valor)})` : 'Sin foto';
}

/** Identifica una imagen por su tamaño y sus últimos caracteres, para notar si cambió. */
function huella(valor: string): string {
  const texto = `${valor}`;
  return texto.startsWith('data:') ? `nueva, ${Math.round(texto.length / 1365)} KB` : `…${texto.slice(-8)}`;
}

function recortar(texto: any): string {
  const t = `${texto ?? ''}`.trim();
  return t.length > 40 ? t.slice(0, 40) + '…' : t || 'sin descripción';
}

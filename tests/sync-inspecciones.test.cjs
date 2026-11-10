const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
const ts = require('../frontend/node_modules/typescript');

const almacen = new Map();
const localStorage = {
  getItem: (key) => almacen.get(key) ?? null,
  setItem: (key, value) => almacen.set(key, value),
  removeItem: (key) => almacen.delete(key),
};

function loadSyncService() {
  const file = path.join(__dirname, '../frontend/src/app/services/sync.service.ts');
  const code = ts.transpileModule(fs.readFileSync(file, 'utf8'), {
    compilerOptions: {module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true},
  }).outputText;
  const exports = {};
  const stub = () => new Proxy(function () {}, {get: (_, key) => (key === 'prototype' ? {} : stub()), apply: () => stub()});
  vm.runInNewContext(code, {
    exports,
    console: {log() {}, warn() {}, error() {}},
    require: () => new Proxy({}, {get: (_, key) => {
      if (key === 'CATALOGOS_DESCARGA_KEY') {
        return 'catalogos_descarga';
      }
      return key === 'Injectable' ? () => () => undefined : stub();
    }}),
    Set, Map, Promise, Object, Array, Date, Error, JSON,
    localStorage,
  });
  return exports.SyncService;
}

const SyncService = loadSyncService();

function fixture({pending = [], responses = {}, resultados = {}}) {
  const service = Object.create(SyncService.prototype);
  const log = {enviadas: [], eliminadas: [], synced: [], errores: {}, conflictos: {}, avisos: [], limpiadas: [], fotos: []};
  const whereLocalId = (localId) => ({
    equals: () => ({
      first: async () => ({id: 1, local_id: localId}),
      modify: async (changes) => {
        if (typeof changes === 'function') {
          log.limpiadas.push(localId);
        } else {
          log.errores[localId] = changes.sync_error;
          log.conflictos[localId] = changes.sync_conflict;
        }
      },
    }),
  });

  service.storageService = {
    getPendingInspecciones: async () => pending,
    markInspeccionAsSynced: async (localId) => log.synced.push(localId),
  };
  service.databaseService = {
    inspecciones: {where: () => ({equals: (localId) => whereLocalId(localId).equals()}), delete: async () => {}},
    resultados_inspeccion: {update: async (id, cambios) => log.fotos.push({id, cambios})},
    getInspeccionAreasByLocalId: async () => [],
    getInspeccionInspectoresByLocalId: async () => [],
    getResultadosByLocalId: async (localId) => resultados[localId] ?? [],
  };
  service.imageService = {optimizeDataUrl: async (value) => (value === 'grande' ? 'reducida' : value)};
  service.apiService = {
    post: async (_, body) => log.eliminadas.push(body.local_id),
    syncInspecciones: ([payload]) => {
      log.enviadas.push(payload);
      return {
        toPromise: async () => {
          const response = responses[payload.local_id];
          if (response instanceof Error) {
            throw response;
          }
          return response ?? {data: {sincronizados: [{local_id: payload.local_id, server_id: 9}], errores: []}};
        },
      };
    },
  };
  service.conflictsSubject = {next: (lista) => log.avisos.push(...lista)};
  return {service, log};
}

test('envía una petición por inspección', async () => {
  const {service, log} = fixture({pending: [{local_id: 'a'}, {local_id: 'b'}]});

  assert.equal(await service.syncInspecciones(), 0);
  assert.deepEqual(log.enviadas.map((p) => p.local_id), ['a', 'b']);
  assert.deepEqual(log.synced, ['a', 'b']);
});

test('una inspección fallida no bloquea a las demás', async () => {
  const {service, log} = fixture({
    pending: [{local_id: 'a'}, {local_id: 'b'}, {local_id: 'c'}],
    responses: {b: new Error('Error 413: Content Too Large')},
  });

  assert.equal(await service.syncInspecciones(), 1);
  assert.deepEqual(log.synced, ['a', 'c']);
  assert.match(log.errores.b, /tamaño/);
});

test('un rechazo del servidor queda registrado', async () => {
  const {service, log} = fixture({
    pending: [{local_id: 'a'}],
    responses: {a: {data: {sincronizados: [], errores: [{local_id: 'a', message: 'Sin permiso', forbidden: true}]}}},
  });

  assert.equal(await service.syncInspecciones(), 1);
  assert.equal(log.errores.a, 'Sin permiso');
});

test('sin conexión con el servidor se detiene y no marca errores', async () => {
  const {service, log} = fixture({
    pending: [{local_id: 'a'}, {local_id: 'b'}],
    responses: {a: new Error('Error 0: Unknown Error')},
  });

  await assert.rejects(service.syncInspecciones());
  assert.equal(log.enviadas.length, 1);
  assert.deepEqual(log.errores, {});
});

for (const [status, mensaje] of [[401, 'Unauthenticated.'], [429, 'Too Many Attempts.']]) {
  test(`un ${status} detiene el envío y no marca las inspecciones`, async () => {
    const {service, log} = fixture({
      pending: [{local_id: 'a'}, {local_id: 'b'}],
      responses: {a: Object.assign(new Error(mensaje), {status})},
    });

    await assert.rejects(service.syncInspecciones());
    assert.equal(log.enviadas.length, 1);
    assert.deepEqual(log.errores, {});
    assert.deepEqual(log.synced, []);
  });
}

test('una inspección eliminada no se reenvía', async () => {
  const {service, log} = fixture({pending: [{local_id: 'borrada', deleted: true}, {local_id: 'viva'}]});

  await service.syncInspecciones();

  assert.deepEqual(log.eliminadas, ['borrada']);
  assert.deepEqual(log.enviadas.map((p) => p.local_id), ['viva']);
});

test('reduce y conserva las fotos pendientes sin optimizar', async () => {
  const {service, log} = fixture({
    pending: [{local_id: 'a'}],
    resultados: {a: [{id: 7, registro_fotografico_inicial: 'grande', registro_fotografico_final: 'inspecciones/x.jpg'}]},
  });

  await service.syncInspecciones();

  assert.equal(log.enviadas[0].resultados[0].registro_fotografico_inicial, 'reducida');
  assert.equal(log.enviadas[0].resultados[0].registro_fotografico_final, 'inspecciones/x.jpg');
  assert.deepEqual(JSON.parse(JSON.stringify(log.fotos)), [{id: 7, cambios: {registro_fotografico_inicial: 'reducida'}}]);
});

test('no envía el error local al servidor y lo limpia al sincronizar', async () => {
  const {service, log} = fixture({pending: [{id: 3, local_id: 'a', sync_error: 'antes'}]});

  await service.syncInspecciones();

  assert.equal('sync_error' in log.enviadas[0], false);
  assert.equal('id' in log.enviadas[0], false);
  assert.deepEqual(log.limpiadas, ['a']);
});

test('la descarga no sobrescribe inspecciones pendientes', async () => {
  const service = Object.create(SyncService.prototype);
  const guardadas = [];
  const relaciones = [];
  service.apiService = {
    downloadInspecciones: () => ({
      toPromise: async () => ({
        data: [{id: 1, local_id: 'pendiente', comentario: 'servidor'}, {id: 2, local_id: 'al-dia', comentario: 'servidor'}],
        pagination: {last_page: 1},
      }),
    }),
  };
  service.storageService = {
    getAllInspecciones: async () => [
      {id: 10, local_id: 'pendiente', synced: false, comentario: 'local'},
      {id: 11, local_id: 'al-dia', synced: true, comentario: 'viejo'},
    ],
    saveInspecciones: async (items) => guardadas.push(...items),
  };
  service.guardarRelacionesInspecciones = async (items) => relaciones.push(...items);

  await service.downloadInspecciones();

  assert.deepEqual(guardadas.map((i) => i.local_id), ['al-dia']);
  assert.deepEqual(relaciones.map((i) => i.local_id), ['al-dia']);
});

function descarga({locales = 1, fallaAlGuardar = false} = {}) {
  const service = Object.create(SyncService.prototype);
  const pedidos = [];
  let hora = 0;
  service.apiService = {
    downloadInspecciones: (page, perPage, desde) => ({
      toPromise: async () => {
        pedidos.push(desde);
        hora += 1;
        return {data: [{id: 1, local_id: 'a'}], pagination: {last_page: 1}, timestamp: `servidor-${hora}`};
      },
    }),
  };
  service.storageService = {
    getAllInspecciones: async () => [],
    saveInspecciones: async () => {
      if (fallaAlGuardar) {
        throw new Error('sin espacio');
      }
    },
  };
  service.databaseService = {inspecciones: {count: async () => locales}};
  service.guardarRelacionesInspecciones = async () => {};
  return {service, pedidos};
}

test('la primera descarga es completa y las siguientes usan el cursor del servidor', async () => {
  almacen.clear();
  const {service, pedidos} = descarga();

  await service.downloadInspecciones();
  await service.downloadInspecciones();
  await service.downloadInspecciones();

  assert.deepEqual(pedidos, [undefined, 'servidor-1', 'servidor-2']);
});

test('una descarga fallida no avanza el cursor', async () => {
  almacen.clear();
  await descarga().service.downloadInspecciones();
  const {service, pedidos} = descarga({fallaAlGuardar: true});

  await assert.rejects(service.downloadInspecciones());
  await assert.rejects(service.downloadInspecciones());

  assert.deepEqual(pedidos, ['servidor-1', 'servidor-1']);
});

test('sin inspecciones locales la descarga es completa', async () => {
  almacen.clear();
  await descarga().service.downloadInspecciones();
  const {service, pedidos} = descarga({locales: 0});

  await service.downloadInspecciones();

  assert.deepEqual(pedidos, [undefined]);
});

test('al iniciar sesión la descarga es completa', async () => {
  almacen.clear();
  await descarga().service.downloadInspecciones();
  const {service, pedidos} = descarga();

  await service.downloadInspecciones({completa: true});

  assert.deepEqual(pedidos, [undefined]);
});

test('una vez al día la descarga es completa', async () => {
  almacen.clear();
  almacen.set('inspecciones_descarga', JSON.stringify({cursor: 'viejo', ultimaCompleta: Date.now() - 25 * 60 * 60 * 1000}));
  const {service, pedidos} = descarga();

  await service.downloadInspecciones();

  assert.deepEqual(pedidos, [undefined]);
});

function catalogos({vacias = [], respuesta, falla = false} = {}) {
  const service = Object.create(SyncService.prototype);
  const pedidos = [];
  const guardados = [];
  const tabla = (nombre) => ({count: async () => (vacias.includes(nombre) ? 0 : 3)});
  service.apiService = {
    getCatalogos: (versiones) => ({
      toPromise: async () => {
        pedidos.push(JSON.parse(JSON.stringify(versiones)));
        return respuesta ?? {data: {}, versiones: {areas: 'a2', cargos: 'c2'}};
      },
    }),
  };
  service.storageService = {
    saveCatalogos: async (data) => {
      if (falla) {
        throw new Error('sin espacio');
      }
      guardados.push(data);
    },
  };
  service.databaseService = {areas: tabla('areas'), cargos: tabla('cargos')};
  return {service, pedidos, guardados};
}

const guardarCatalogos = (extra = {}) => almacen.set('catalogos_descarga', JSON.stringify({
  versiones: {areas: 'a1', cargos: 'c1'}, ultima: Date.now(), ultimaCompleta: Date.now(), ...extra,
}));

test('los catálogos envían las versiones guardadas', async () => {
  almacen.clear();
  guardarCatalogos();
  const {service, pedidos} = catalogos();

  assert.equal(await service.downloadCatalogos(), true);

  assert.deepEqual(pedidos, [{areas: 'a1', cargos: 'c1'}]);
  assert.deepEqual(JSON.parse(almacen.get('catalogos_descarga')).versiones, {areas: 'a2', cargos: 'c2'});
});

test('un catálogo local vacío se vuelve a pedir', async () => {
  almacen.clear();
  guardarCatalogos();
  const {service, pedidos} = catalogos({vacias: ['areas']});

  await service.downloadCatalogos();

  assert.deepEqual(pedidos, [{cargos: 'c1'}]);
});

test('la sincronización manual ignora las versiones de catálogos', async () => {
  almacen.clear();
  guardarCatalogos();
  const {service, pedidos} = catalogos();

  await service.downloadCatalogos({completa: true});

  assert.deepEqual(pedidos, [{}]);
});

test('una vez al día los catálogos ignoran las versiones', async () => {
  almacen.clear();
  guardarCatalogos({ultimaCompleta: Date.now() - 25 * 60 * 60 * 1000});
  const {service, pedidos} = catalogos();

  await service.downloadCatalogos();

  assert.deepEqual(pedidos, [{}]);
});

test('si falla el guardado no se actualizan las versiones', async () => {
  almacen.clear();
  guardarCatalogos();
  const {service} = catalogos({falla: true});

  assert.equal(await service.downloadCatalogos(), false);

  assert.deepEqual(JSON.parse(almacen.get('catalogos_descarga')).versiones, {areas: 'a1', cargos: 'c1'});
});

test('los catálogos se consultan solo una vez por hora', () => {
  almacen.clear();
  const {service} = catalogos();

  assert.equal(service.catalogosVencidos(), true);
  guardarCatalogos();
  assert.equal(service.catalogosVencidos(), false);
  guardarCatalogos({ultima: Date.now() - 61 * 60 * 1000});
  assert.equal(service.catalogosVencidos(), true);
});

const conflicto = {data: {sincronizados: [], errores: [{local_id: 'a', conflict: true, server_version: 9, message: 'Conflicto'}]}};

test('un conflicto conserva los cambios locales y avisa', async () => {
  const {service, log} = fixture({pending: [{local_id: 'a', version: 3}], responses: {a: conflicto}});

  await service.syncInspecciones();

  assert.deepEqual(JSON.parse(JSON.stringify(log.conflictos.a)), {server_version: 9});
  assert.deepEqual(log.synced, []);
  assert.equal(log.avisos.length, 1);
});

test('una inspección en conflicto no se reenvía ni repite el aviso', async () => {
  const {service, log} = fixture({pending: [{local_id: 'a', sync_conflict: {server_version: 9}}, {local_id: 'b'}]});

  assert.equal(await service.syncInspecciones(), 1);

  assert.deepEqual(log.enviadas.map((p) => p.local_id), ['b']);
  assert.equal(log.avisos.length, 0);
});

test('la versión local se envía y el marcador de conflicto no', async () => {
  const {service, log} = fixture({pending: [{local_id: 'a', version: 4}]});

  await service.syncInspecciones();

  assert.equal(log.enviadas[0].version, 4);
  assert.equal('sync_conflict' in log.enviadas[0], false);
});

function resolucion(refresco = true) {
  const service = Object.create(SyncService.prototype);
  const inspeccion = {local_id: 'a', version: 3, sync_conflict: {server_version: 9}, sync_error: 'Conflicto'};
  let sincronizaciones = 0;
  service.databaseService = {inspecciones: {where: () => ({equals: () => ({modify: async (fn) => fn(inspeccion)})})}};
  service.refreshSingleInspeccion = async () => refresco;
  service.syncAll = async () => {
    sincronizaciones += 1;
    return {success: true};
  };
  return {service, inspeccion, sincronizaciones: () => sincronizaciones};
}

test('conservar la mía adopta la versión del servidor y vuelve a subir', async () => {
  const {service, inspeccion, sincronizaciones} = resolucion();

  assert.equal(await service.resolverConflicto('a', 'mia'), true);

  assert.equal(inspeccion.version, 9);
  assert.equal('sync_conflict' in inspeccion, false);
  assert.equal('sync_error' in inspeccion, false);
  assert.equal(sincronizaciones(), 1);
});

test('usar la del servidor limpia el conflicto sin subir nada', async () => {
  const {service, inspeccion, sincronizaciones} = resolucion();

  assert.equal(await service.resolverConflicto('a', 'servidor'), true);

  assert.equal('sync_conflict' in inspeccion, false);
  assert.equal(sincronizaciones(), 0);
});

test('si no se puede traer la versión del servidor el conflicto sigue', async () => {
  const {service, inspeccion} = resolucion(false);

  assert.equal(await service.resolverConflicto('a', 'servidor'), false);

  assert.deepEqual(inspeccion.sync_conflict, {server_version: 9});
});

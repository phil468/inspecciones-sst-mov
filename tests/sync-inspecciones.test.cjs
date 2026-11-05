const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
const ts = require('../frontend/node_modules/typescript');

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
    require: () => new Proxy({}, {get: (_, key) => (key === 'Injectable' ? () => () => undefined : stub())}),
    Set, Map, Promise, Object, Array, Date, Error, JSON,
  });
  return exports.SyncService;
}

const SyncService = loadSyncService();

function fixture({pending = [], responses = {}, resultados = {}}) {
  const service = Object.create(SyncService.prototype);
  const log = {enviadas: [], eliminadas: [], synced: [], errores: {}, limpiadas: [], fotos: []};
  const whereLocalId = (localId) => ({
    equals: () => ({
      first: async () => ({id: 1, local_id: localId}),
      modify: async (changes) => {
        if (typeof changes === 'function') {
          log.limpiadas.push(localId);
        } else {
          log.errores[localId] = changes.sync_error;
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
  service.conflictsSubject = {next() {}};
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

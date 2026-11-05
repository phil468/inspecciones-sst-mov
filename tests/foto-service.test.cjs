const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
const ts = require('../frontend/node_modules/typescript');
const rxjs = require('../frontend/node_modules/rxjs');

function crearServicio(respuesta) {
  const file = path.join(__dirname, '../frontend/src/app/services/foto.service.ts');
  const code = ts.transpileModule(fs.readFileSync(file, 'utf8'), {
    compilerOptions: {module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true},
  }).outputText;
  const exports = {};
  const log = {peticiones: [], revocadas: []};
  let creadas = 0;
  const modules = {
    rxjs,
    '@angular/core': {Injectable: () => () => undefined},
    '@angular/common/http': {HttpClient: class {}},
    '../../environments/environment': {environment: {apiUrl: 'http://api/v1'}},
  };
  vm.runInNewContext(code, {
    exports,
    require: (name) => modules[name],
    console: {warn() {}},
    URL: {
      createObjectURL: () => `blob:foto-${(creadas += 1)}`,
      revokeObjectURL: (url) => log.revocadas.push(url),
    },
    Map, Promise,
  });
  const http = {
    get: (url, opciones) => {
      log.peticiones.push({url, opciones});
      return respuesta();
    },
  };
  return {servicio: new exports.FotoService(http), log};
}

const ok = () => rxjs.of({});

test('una foto local se muestra sin llamar al servidor', async () => {
  const {servicio, log} = crearServicio(ok);

  assert.equal(await servicio.obtenerUrl('data:image/jpeg;base64,abc'), 'data:image/jpeg;base64,abc');
  assert.equal(await servicio.obtenerUrl('a'.repeat(1200)), `data:image/jpeg;base64,${'a'.repeat(1200)}`);
  assert.equal(await servicio.obtenerUrl(''), '');
  assert.equal(log.peticiones.length, 0);
});

test('una ruta del servidor se pide a la API y se reutiliza', async () => {
  const {servicio, log} = crearServicio(ok);

  const primera = await servicio.obtenerUrl('inspecciones/a.jpg');
  const segunda = await servicio.obtenerUrl('inspecciones/a.jpg');

  assert.equal(primera, 'blob:foto-1');
  assert.equal(segunda, primera);
  assert.equal(log.peticiones.length, 1);
  assert.equal(log.peticiones[0].url, 'http://api/v1/fotos');
  assert.equal(log.peticiones[0].opciones.params.path, 'inspecciones/a.jpg');
  assert.equal(log.peticiones[0].opciones.responseType, 'blob');
});

test('un fallo no queda guardado y se puede reintentar', async () => {
  let intentos = 0;
  const {servicio} = crearServicio(() => {
    intentos += 1;
    return intentos === 1 ? rxjs.throwError(() => new Error('sin red')) : rxjs.of({});
  });

  assert.equal(await servicio.obtenerUrl('inspecciones/a.jpg'), '');
  assert.equal(await servicio.obtenerUrl('inspecciones/a.jpg'), 'blob:foto-1');
});

test('al cerrar sesión se liberan las fotos', async () => {
  const {servicio, log} = crearServicio(ok);
  await servicio.obtenerUrl('inspecciones/a.jpg');

  servicio.limpiar();
  await new Promise((resolve) => setImmediate(resolve));
  await servicio.obtenerUrl('inspecciones/a.jpg');

  assert.deepEqual(log.revocadas, ['blob:foto-1']);
  assert.equal(log.peticiones.length, 2);
});

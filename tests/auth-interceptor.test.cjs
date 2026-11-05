const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
const ts = require('../frontend/node_modules/typescript');
const rxjs = require('../frontend/node_modules/rxjs');

function loadInterceptor(authService, router) {
  const file = path.join(__dirname, '../frontend/src/app/interceptors/auth.interceptor.ts');
  const code = ts.transpileModule(fs.readFileSync(file, 'utf8'), {
    compilerOptions: {module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022},
  }).outputText;
  const exports = {};
  const Router = class {};
  const AuthService = class {};
  const modules = {
    rxjs,
    '@angular/core': {inject: (token) => (token === Router ? router : authService)},
    '@angular/router': {Router},
    '@angular/common/http': {},
    '../services/auth.service': {AuthService},
  };
  vm.runInNewContext(code, {exports, console: {warn() {}, error() {}}, require: (name) => modules[name]});
  return exports.authInterceptor;
}

function run(error) {
  const log = {clearSession: 0, logout: 0, navigate: []};
  const authService = {
    getToken: () => 'vencido',
    clearSession: () => { log.clearSession += 1; },
    logout: () => { log.logout += 1; },
  };
  const interceptor = loadInterceptor(authService, {navigate: (ruta) => log.navigate.push(ruta[0])});
  const req = {url: '/api/v1/inspecciones', clone() { return this; }};
  interceptor(req, () => rxjs.throwError(() => error)).subscribe({error() {}});
  return log;
}

test('un token vencido limpia la sesión sin volver a llamar al servidor', () => {
  const log = run({status: 401, error: {message: 'Unauthenticated.'}});

  assert.equal(log.clearSession, 1);
  assert.equal(log.logout, 0);
  assert.deepEqual(log.navigate, ['/login']);
});

test('credenciales incorrectas no cierran la sesión', () => {
  const log = run({status: 401, error: {message: 'Credenciales incorrectas'}});

  assert.equal(log.clearSession, 0);
  assert.deepEqual(log.navigate, []);
});

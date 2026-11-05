const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
const ts = require('../frontend/node_modules/typescript');
function load(relative, name) {
  const source = fs.readFileSync(path.join(__dirname, '../frontend/src/app/pages/empresas', relative), 'utf8');
  const code = ts.transpileModule(source, {compilerOptions: {module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true}}).outputText;
  const exports = {};
  vm.runInNewContext(code, {exports, console: {error() {}}, require: () => new Proxy({}, {get: (_, key) => key === 'Component' ? () => () => {} : () => {}})});
  return exports[name];
}
const List = load('empresas-lista/empresas-lista.page.ts', 'EmpresasListaPage');
const Form = load('empresas-form/empresas-form.page.ts', 'EmpresasFormPage');
function listFixture(online, get) {
  const page = Object.create(List.prototype);
  const rows = [{id: 1, name: 'Movitecnica actualizada', activo: true}];
  Object.assign(page, {searchTerm: '', isOnline: false, databaseService: {getEmpresas: async () => rows, empresas: {}, transaction: async () => {}}, networkService: {getCurrentStatus: async () => online}, apiService: {get}, loadingController: {create: async () => ({present: async () => {}, dismiss: async () => {}})}, showToast: async () => {}});
  return page;
}
test('Offline: conserva la empresa guardada y no consulta la API', async () => {
  const page = listFixture(false, () => assert.fail('No debe consultar API'));
  await page.loadEmpresas();
  assert.equal(page.empresasFiltradas[0].name, 'Movitecnica actualizada');
});
test('Conexion detectada tarde: refresca tambien empresas inactivas', async () => {
  const page = listFixture(true, async (url) => {assert.equal(url, '/empresas?solo_activas=false'); return {success: true, data: [{id: 1, name: 'Nuevo nombre', activo: false}]};});
  await page.loadEmpresas();
  assert.equal(page.empresasFiltradas[0].name, 'Nuevo nombre');
  assert.equal(page.empresasFiltradas[0].activo, false);
});
test('API inaccesible: sigue mostrando la copia offline', async () => {
  const page = listFixture(true, async () => {throw Error('Servidor no disponible');});
  await page.loadEmpresas();
  assert.equal(page.empresasFiltradas[0].name, 'Movitecnica actualizada');
});
test('Editar empresa: persiste respuesta del servidor antes de navegar', async () => {
  const page = Object.create(Form.prototype);
  const events = [];
  const saved = {id: 1, name: 'Movitecnica', activo: true};
  Object.assign(page, {empresaForm: {invalid: false, value: saved}, isOnline: true, isEditMode: true, empresaId: 1, apiService: {put: async () => ({success: true, data: saved})}, databaseService: {empresas: {put: async row => {assert.equal(row, saved); events.push('cache');}}}, router: {navigate: () => events.push('navigate')}, showToast: async () => {}, loadingController: {create: async () => ({present: async () => {}, dismiss: async () => {}})}});
  await page.guardar();
  assert.deepEqual(events, ['cache', 'navigate']);
});

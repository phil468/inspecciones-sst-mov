// Entorno para el despliegue en IIS (backend C#): la API sirve esta app en la misma dirección,
// en la raíz de su propio sitio de IIS (app_sst_sig), así que las rutas son relativas al servidor y
// sirven igual con el dominio (https://sst.movitecnica.pe) que con la IP interna (http://192.168.200.71:8006). Se compila con:
//   npx ng build --configuration iis

export const environment = {
  production: true,
  apiUrl: '/api/v1',
  appName: 'Inspecciones SST',
  version: '1.0.0',
  api: {
    timeout: 30000,
    retryAttempts: 3,
  },
  sync: {
    autoSyncInterval: 5 * 60 * 1000,
    enableAutoSync: true,
    maxRetries: 3,
  },
  // Avisos en tiempo real (SignalR): solo existen en el backend C#.
  avisosEnVivo: true,
  storage: {
    dbName: 'inspeccionessst_db',
    dbVersion: 1,
  },
};

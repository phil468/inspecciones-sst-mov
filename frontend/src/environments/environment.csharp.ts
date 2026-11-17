// Entorno para probar la app contra el backend en C# (backend-net/) durante la migración.
// Se usa con: npx ng serve --configuration csharp  (puerto 8101, almacenamiento local aparte)

export const environment = {
  production: false,
  apiUrl: 'http://localhost:8001/api/v1',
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

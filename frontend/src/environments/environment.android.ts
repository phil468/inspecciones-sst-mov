// Entorno de la app Android (APK, Capacitor). La app corre dentro del teléfono (origen
// https://localhost), así que la API va con su dirección completa. Se compila con:
//   npx ng build --configuration android   (o .\build-android.ps1)

export const environment = {
  production: true,
  apiUrl: 'https://sst.movitecnica.pe/api/v1',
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
  // Notificaciones push nativas: requieren configurar Firebase (google-services.json). Sin eso,
  // registrar el dispositivo cierra la app, así que quedan apagadas.
  pushNativo: false,
  storage: {
    dbName: 'inspeccionessst_db',
    dbVersion: 1,
  },
};

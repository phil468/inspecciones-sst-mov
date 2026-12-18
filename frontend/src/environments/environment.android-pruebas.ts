// App Android de PRUEBAS (sstpruebas.movitecnica.pe). Se instala junto a la de producción: otro
// identificador (pe.movitecnica.inspeccionessst.pruebas), otro nombre y su propio enlace de regreso
// del ingreso con Microsoft. Se compila con:
//   .\build-android.ps1 -Entorno Pruebas

export const environment = {
  production: true,
  apiUrl: 'https://sstpruebas.movitecnica.pe/api/v1',
  // La cinta se ve aunque el teléfono no tenga señal al abrir la app.
  entorno: 'Pruebas',
  esquemaApp: 'pe.movitecnica.inspeccionessst.pruebas',
  appName: 'SST Pruebas',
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

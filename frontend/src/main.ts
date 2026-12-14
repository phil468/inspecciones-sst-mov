import { bootstrapApplication } from '@angular/platform-browser';
import {
  RouteReuseStrategy,
  provideRouter,
  withPreloading,
  PreloadAllModules,
} from '@angular/router';
import {
  IonicRouteStrategy,
  provideIonicAngular,
} from '@ionic/angular/standalone';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { defineCustomElement as definirSegmento } from '@ionic/core/components/ion-segment.js';
import { defineCustomElement as definirBotonSegmento } from '@ionic/core/components/ion-segment-button.js';

import { routes } from './app/app.routes';
import { AppComponent } from './app/app.component';
import { authInterceptor } from './app/interceptors/auth.interceptor';

// Ionic standalone solo registra los componentes que alguna pantalla importa como IonXxx. Las pestañas
// (ion-segment) se usan con IonicModule y nadie las importa así: en la compilación de producción
// quedaban sin registrar y se veían como texto plano. Se registran aquí, una vez, para toda la app.
definirSegmento();
definirBotonSegmento();

bootstrapApplication(AppComponent, {
  providers: [
    { provide: RouteReuseStrategy, useClass: IonicRouteStrategy },
    provideIonicAngular(),
    provideRouter(routes, withPreloading(PreloadAllModules)),
    provideHttpClient(withInterceptors([authInterceptor])),
  ],
});

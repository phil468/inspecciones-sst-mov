import { Component } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import {
  IonButton,
  IonCard,
  IonCardContent,
  IonContent,
  IonHeader,
  IonInput,
  IonItem,
  IonNote,
  IonTitle,
  IonToolbar,
  ToastController,
} from '@ionic/angular/standalone';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';

/**
 * Cambio de contraseña obligatorio tras recibir una contraseña temporal (usuarios con correo de otro
 * dominio). Hasta cambiarla, el servidor no deja usar el resto de la app.
 */
@Component({
  selector: 'app-cambiar-clave',
  standalone: true,
  imports: [CommonModule, FormsModule, IonHeader, IonToolbar, IonTitle, IonContent, IonCard, IonCardContent, IonItem, IonInput, IonButton, IonNote],
  template: `
    <ion-header>
      <ion-toolbar color="primary"><ion-title>Cambia tu contraseña</ion-title></ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      <ion-card>
        <ion-card-content>
          <p>Entraste con una contraseña temporal. Elige una nueva para continuar.</p>
          <ion-item>
            <ion-input label="Contraseña temporal" labelPlacement="stacked" type="password" [(ngModel)]="actual" autocomplete="current-password"></ion-input>
          </ion-item>
          <ion-item>
            <ion-input label="Contraseña nueva" labelPlacement="stacked" type="password" [(ngModel)]="nueva" autocomplete="new-password"></ion-input>
          </ion-item>
          <ion-item>
            <ion-input label="Repite la contraseña nueva" labelPlacement="stacked" type="password" [(ngModel)]="repetida" autocomplete="new-password"></ion-input>
          </ion-item>
          <ion-note>Al menos 8 caracteres, con letras y números.</ion-note>
          <ion-button expand="block" class="ion-margin-top" (click)="guardar()" [disabled]="guardando || !actual || !nueva">
            {{ guardando ? 'Guardando…' : 'Guardar y continuar' }}
          </ion-button>
          <ion-button expand="block" fill="clear" color="medium" (click)="salir()">Cerrar sesión</ion-button>
        </ion-card-content>
      </ion-card>
    </ion-content>
  `,
})
export class CambiarClavePage {
  actual = '';
  nueva = '';
  repetida = '';
  guardando = false;

  constructor(private api: ApiService, private auth: AuthService, private router: Router, private toast: ToastController) {}

  async guardar(): Promise<void> {
    if (this.nueva !== this.repetida) {
      await this.avisar('Las contraseñas nuevas no coinciden', 'warning');
      return;
    }
    this.guardando = true;
    try {
      await this.api.post('/auth/cambiar-clave', { actual: this.actual, nueva: this.nueva });
      const usuario = this.auth.currentUserValue;
      if (usuario) this.auth.actualizarUsuario({ ...usuario, debe_cambiar_clave: false } as any);
      await this.avisar('Contraseña actualizada', 'success');
      // Recarga para descargar los datos con la sesión ya habilitada.
      window.location.href = '/home';
    } catch (e: any) {
      await this.avisar(e?.error?.message || e?.message || 'No se pudo cambiar la contraseña', 'danger');
    } finally {
      this.guardando = false;
    }
  }

  salir(): void {
    this.auth.clearSession();
    void this.router.navigate(['/login'], { replaceUrl: true });
  }

  private async avisar(message: string, color: string): Promise<void> {
    const t = await this.toast.create({ message, color, duration: 3500, position: 'bottom' });
    await t.present();
  }
}

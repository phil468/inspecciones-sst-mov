import { Component, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { Router } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { AlertController, LoadingController, ToastController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../services/api.service';
import { AuthService } from '../../services/auth.service';
import { StorageService } from '../../services/storage.service';
import { NetworkService } from '../../services/network.service';
import { addIcons } from 'ionicons';
import {
  add,
  createOutline,
  trashOutline,
  arrowBackOutline,
  searchOutline,
  cloudDownloadOutline,
} from 'ionicons/icons';

@Component({
  selector: 'app-fundos-lista',
  templateUrl: './fundos-lista.page.html',
  styleUrls: ['./fundos-lista.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, FormsModule],
})
export class FundosListaPage implements OnInit {
  fundos: any[] = [];
  fundosFiltrados: any[] = [];
  searchTerm = '';
  loading = false;

  constructor(
    private router: Router,
    private apiService: ApiService,
    private authService: AuthService,
    private storageService: StorageService,
    private networkService: NetworkService,
    private alertController: AlertController,
    private toastController: ToastController,
    private loadingCtrl: LoadingController,
  ) {
    addIcons({
      cloudDownloadOutline,
      add,
      createOutline,
      trashOutline,
      arrowBackOutline,
      searchOutline,
    });
  }

  async ngOnInit() {
    await this.loadFundos();
  }

  async ionViewWillEnter() {
    await this.loadFundos();
  }

  async loadFundos() {
    this.loading = true;
    try {
      // 1. Cargar desde IndexedDB primero (offline-first)
      this.fundos = await this.storageService.getFundos();
      this.fundosFiltrados = this.fundos;

      // 2. Si hay conexión, actualizar desde API
      const isOnline = await this.networkService.getCurrentStatus();
      if (isOnline) {
        try {
          const response = await this.apiService.get<any>('/fundos');
          if (response.data) {
            // Actualizar IndexedDB
            await this.storageService.updateFundos(response.data);

            // Actualizar vista
            this.fundos = response.data;
            this.fundosFiltrados = this.fundos;
          }
        } catch (apiError) {
          console.warn(
            'Error al actualizar desde API, usando datos locales:',
            apiError,
          );
        }
      }
    } catch (error) {
      console.error('Error al cargar sedes:', error);
      this.showToast('Error al cargar sedes', 'danger');
    } finally {
      this.loading = false;
    }
  }

  filterFundos(event: any) {
    this.searchTerm = event.target.value?.toLowerCase() || '';
    if (!this.searchTerm) {
      this.fundosFiltrados = this.fundos;
      return;
    }

    this.fundosFiltrados = this.fundos.filter((fundo: any) => {
      return (
        fundo.nombre?.toLowerCase().includes(this.searchTerm) ||
        fundo.ubicacion?.toLowerCase().includes(this.searchTerm)
      );
    });
  }

  /** Crea las sedes que usa el personal vigente del directorio (.31) y aún no están en el catálogo. */
  async actualizarDesdeDirectorio() {
    const loading = await this.loadingCtrl.create({ message: 'Consultando el directorio...' });
    await loading.present();
    try {
      const r: any = await this.apiService.post('/directorio/importar-catalogos', { catalogo: 'sedes' });
      await loading.dismiss();
      await this.showToast(r?.message || 'Catálogo actualizado', 'success');
      await this.loadFundos();
    } catch (error: any) {
      await loading.dismiss();
      await this.showToast(error?.message || 'No se pudo consultar el directorio', 'danger');
    }
  }

  async nuevoFundo() {
    this.router.navigate(['/fundos/nuevo']);
  }

  async editarFundo(id: number) {
    this.router.navigate(['/fundos/editar', id]);
  }

  async eliminarFundo(fundo: any) {
    const alert = await this.alertController.create({
      header: 'Confirmar eliminación',
      message: `¿Está seguro de eliminar la sede "${fundo.nombre}"?`,
      buttons: [
        {
          text: 'Cancelar',
          role: 'cancel',
        },
        {
          text: 'Eliminar',
          role: 'destructive',
          handler: async () => {
            try {
              await this.apiService.delete(`fundos/${fundo.id}`);
              this.showToast('Sede eliminada correctamente', 'success');
              await this.loadFundos();
            } catch (error) {
              console.error('Error al eliminar sede:', error);
              this.showToast('Error al eliminar sede', 'danger');
            }
          },
        },
      ],
    });

    await alert.present();
  }

  async showToast(message: string, color: string) {
    const toast = await this.toastController.create({
      message,
      duration: 3000,
      position: 'bottom',
      color,
    });
    await toast.present();
  }

  goBack() {
    this.router.navigate(['/mantenimiento']);
  }

  hasPermission(permission: string): boolean {
    return this.authService.hasPermission(permission);
  }
}

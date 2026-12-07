import { Component, OnInit, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import {
  FormBuilder,
  FormGroup,
  Validators,
  ReactiveFormsModule,
} from '@angular/forms';
import { Router, ActivatedRoute } from '@angular/router';
import { IonicModule } from '@ionic/angular';
import { ToastController, LoadingController } from '@ionic/angular/standalone';
import { CommonModule } from '@angular/common';
import { ApiService } from '../../services/api.service';
import { BotonEliminarComponent } from '../../components/lista-catalogo/boton-eliminar.component';
import { AuthService } from '../../services/auth.service';
import { addIcons } from 'ionicons';
import { arrowBackOutline, saveOutline } from 'ionicons/icons';

@Component({
  selector: 'app-fundos-form',
  templateUrl: './fundos-form.page.html',
  styleUrls: ['./fundos-form.page.scss'],
  standalone: true,
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [IonicModule, CommonModule, ReactiveFormsModule, BotonEliminarComponent],
})
export class FundosFormPage implements OnInit {
  fundoForm!: FormGroup;
  isEditMode = false;
  fundoId?: number;
  /** Sin permiso para editar, la ficha se abre en solo lectura. */
  soloLectura = false;
  readonly eliminarRegistro = () => this.apiService.delete(`fundos/${this.fundoId}`);


  constructor(
    private fb: FormBuilder,
    private router: Router,
    private route: ActivatedRoute,
    private apiService: ApiService,
    private toastController: ToastController,
    private loadingController: LoadingController,
    private auth: AuthService,
  ) {
    addIcons({ arrowBackOutline, saveOutline });
  }

  async ngOnInit() {
    this.initForm();

    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.isEditMode = true;
      this.fundoId = parseInt(id, 10);
      if (!this.auth.hasPermission('fundos.update')) {
        this.soloLectura = true;
        this.fundoForm.disable();
      }
      await this.loadFundo();
    }
  }

  initForm() {
    this.fundoForm = this.fb.group({
      nombre: ['', Validators.required],
      ubicacion: [''],
      // Sale en el formato de inspección SIG-FR-056 ("N° trabajadores en el centro laboral").
      numero_trabajadores: [null as number | null, [Validators.min(0), Validators.max(1000000)]],
      activo: [true],
    });
  }

  async loadFundo() {
    const loading = await this.loadingController.create({
      message: 'Cargando sede...',
    });
    await loading.present();

    try {
      const response = await this.apiService.get<any>(`fundos/${this.fundoId}`);
      this.fundoForm.patchValue(response.data);
    } catch (error) {
      console.error('Error al cargar sede:', error);
      this.showToast('Error al cargar sede', 'danger');
      this.goBack();
    } finally {
      await loading.dismiss();
    }
  }

  async onSubmit() {
    if (this.fundoForm.invalid) {
      this.showToast(
        'Por favor complete todos los campos requeridos',
        'warning',
      );
      return;
    }

    const loading = await this.loadingController.create({
      message: this.isEditMode ? 'Actualizando sede...' : 'Creando sede...',
    });
    await loading.present();

    try {
      const valor = this.fundoForm.value;
      const numero = valor.numero_trabajadores;
      const data = {
        ...valor,
        numero_trabajadores: numero === '' || numero == null ? null : Math.trunc(Number(numero)),
      };

      if (this.isEditMode) {
        await this.apiService.put(`fundos/${this.fundoId}`, data);
        this.showToast('Sede actualizada correctamente', 'success');
      } else {
        await this.apiService.post('fundos', data);
        this.showToast('Sede creada correctamente', 'success');
      }

      this.goBack();
    } catch (error) {
      console.error('Error al guardar sede:', error);
      this.showToast('Error al guardar sede', 'danger');
    } finally {
      await loading.dismiss();
    }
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

  get puedeEliminar(): boolean {
    return this.isEditMode && this.auth.hasPermission('fundos.delete');
  }

  goBack() {
    this.router.navigate(['/fundos']);
  }
}

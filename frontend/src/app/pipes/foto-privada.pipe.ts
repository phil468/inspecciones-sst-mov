import { Pipe, PipeTransform } from '@angular/core';
import { FotoService } from '../services/foto.service';

/** Uso: [src]="(ruta | fotoPrivada | async) ?? ''" */
@Pipe({ name: 'fotoPrivada', standalone: true })
export class FotoPrivadaPipe implements PipeTransform {
  constructor(private fotoService: FotoService) {}

  transform(valor: string | null | undefined): Promise<string> {
    return this.fotoService.obtenerUrl(valor);
  }
}

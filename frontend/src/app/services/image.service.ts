import { Injectable } from '@angular/core';

const MAX_DIMENSION = 1600;
const JPEG_QUALITY = 0.75;
const ALREADY_LIGHT_CHARS = 700_000; // ~500 KB de imagen en base64

/**
 * Reduce las fotos antes de guardarlas o enviarlas al servidor.
 */
@Injectable({
  providedIn: 'root',
})
export class ImageService {
  /**
   * Devuelve la imagen con su lado mayor limitado a 1600 px, en JPEG.
   *
   * Solo procesa data URLs: las rutas del servidor se devuelven tal cual. Si la
   * imagen ya es ligera o no se puede procesar, se conserva la original para no
   * perder calidad en cada reintento ni perder la foto.
   */
  async optimizeDataUrl(dataUrl: string): Promise<string> {
    if (!dataUrl?.startsWith('data:image/')) {
      return dataUrl;
    }

    try {
      const image = await this.loadImage(dataUrl);
      const longestSide = Math.max(image.naturalWidth, image.naturalHeight);

      if (
        longestSide <= MAX_DIMENSION &&
        dataUrl.length <= ALREADY_LIGHT_CHARS
      ) {
        return dataUrl;
      }

      const scale = Math.min(1, MAX_DIMENSION / longestSide);
      const canvas = document.createElement('canvas');
      canvas.width = Math.round(image.naturalWidth * scale);
      canvas.height = Math.round(image.naturalHeight * scale);

      const context = canvas.getContext('2d');
      if (!context) {
        return dataUrl;
      }

      // JPEG no admite transparencia: sin este fondo quedaría negra.
      context.fillStyle = '#ffffff';
      context.fillRect(0, 0, canvas.width, canvas.height);
      context.drawImage(image, 0, 0, canvas.width, canvas.height);

      const optimized = canvas.toDataURL('image/jpeg', JPEG_QUALITY);
      return optimized.length < dataUrl.length ? optimized : dataUrl;
    } catch (error) {
      console.warn('No se pudo optimizar la imagen, se usa la original', error);
      return dataUrl;
    }
  }

  private loadImage(src: string): Promise<HTMLImageElement> {
    return new Promise((resolve, reject) => {
      const image = new Image();
      image.onload = () => resolve(image);
      image.onerror = () => reject(new Error('Imagen no válida'));
      image.src = src;
    });
  }
}

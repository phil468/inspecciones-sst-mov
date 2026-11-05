<?php

namespace App\Helpers;

use Illuminate\Support\Facades\Storage;
use Illuminate\Support\Str;

class ImageHelper
{
    public const DISK = 'fotos';

    private const ALLOWED_IMAGE_TYPES = [
        'image/jpeg' => 'jpg',
        'image/png' => 'png',
        'image/webp' => 'webp',
    ];

    private const MAX_IMAGE_BYTES = 10 * 1024 * 1024;

    private const SAFE_STORED_PATH = '#^[A-Za-z0-9_-]+(?:/[A-Za-z0-9_.-]+)*\.(?:jpe?g|png|webp)$#i';

    /**
     * Verifica si un string es una imagen base64
     */
    public static function isBase64Image(?string $data): bool
    {
        if (empty($data)) {
            return false;
        }
        
        // Si empieza con data:image/ es base64
        if (preg_match('/^data:image\//', $data)) {
            return true;
        }
        
        // Si es un string muy largo sin extensión de archivo, probablemente es base64
        if (strlen($data) > 1000 && !preg_match('/\.(jpg|jpeg|png|gif|webp)$/i', $data)) {
            return true;
        }
        
        return false;
    }

    /**
     * Guarda una imagen base64 en el filesystem y retorna la ruta
     * 
     * @param string $base64Data La imagen en formato base64 (con o sin prefijo data:image)
     * @param string $folder La carpeta donde guardar (ej: 'inspecciones/fotos_iniciales')
     * @param string $prefix Prefijo para el nombre del archivo
     * @return string|null La ruta del archivo guardado o null si falla
     */
    public static function saveBase64Image(string $base64Data, string $folder, string $prefix = 'img'): ?string
    {
        try {
            $image = self::decodeBase64Image($base64Data);

            if ($image === null) {
                \Log::warning('Imagen base64 rechazada: contenido no permitido', ['folder' => $folder]);
                return null;
            }

            // Generar nombre único
            $filename = $prefix . '_' . Str::random(10) . '.' . $image['extension'];
            $path = trim($folder, '/') . '/' . $filename;

            // Guardar archivo
            Storage::disk(self::DISK)->put($path, $image['bytes']);

            return $path;
        } catch (\Exception $e) {
            \Log::error('Error al guardar imagen base64: ' . $e->getMessage());
            return null;
        }
    }

    /**
     * Decodifica y valida una imagen base64.
     *
     * La extensión se obtiene del contenido real del archivo, nunca del prefijo
     * enviado por el cliente.
     *
     * @return array{bytes: string, extension: string}|null
     */
    public static function decodeBase64Image(string $base64Data): ?array
    {
        $encoded = preg_replace('/^data:image\/[^;,]+;base64,/i', '', $base64Data, 1);
        $bytes = base64_decode((string) $encoded, true);

        if ($bytes === false || $bytes === '' || strlen($bytes) > self::MAX_IMAGE_BYTES) {
            return null;
        }

        $mime = (new \finfo(FILEINFO_MIME_TYPE))->buffer($bytes);
        $extension = self::ALLOWED_IMAGE_TYPES[$mime] ?? null;

        if ($extension === null || @getimagesizefromstring($bytes) === false) {
            return null;
        }

        return ['bytes' => $bytes, 'extension' => $extension];
    }

    /**
     * Convierte un valor guardado en una ruta relativa segura del disco de fotos.
     *
     * Acepta rutas relativas, rutas con prefijo /storage/ y URLs de este mismo
     * servidor. Devuelve null para URLs externas, rutas absolutas, recorridos
     * de directorio y archivos que no son imágenes.
     */
    public static function normalizeStoredPath(?string $value): ?string
    {
        $path = trim((string) $value);

        if (preg_match('#^https?://#i', $path)) {
            $host = parse_url($path, PHP_URL_HOST);
            $appHost = parse_url((string) config('app.url'), PHP_URL_HOST);

            if (!$host || !$appHost || strcasecmp($host, $appHost) !== 0) {
                return null;
            }

            $urlPath = (string) parse_url($path, PHP_URL_PATH);
            $position = strpos($urlPath, '/storage/');

            if ($position === false) {
                return null;
            }

            $path = substr($urlPath, $position + strlen('/storage/'));
        } else {
            $path = (string) preg_replace('#^/?storage/#', '', $path);
        }

        if (str_contains($path, '..') || !preg_match(self::SAFE_STORED_PATH, $path)) {
            return null;
        }

        return $path;
    }

    /**
     * Procesa un campo de imagen: si es base64 lo guarda en filesystem, si ya es
     * ruta la normaliza. Cualquier otro valor se descarta.
     *
     * @param string|null $imageData El dato de la imagen (base64 o ruta)
     * @param string $folder La carpeta donde guardar
     * @param string $prefix Prefijo para el nombre del archivo
     * @return string|null La ruta del archivo
     */
    public static function processImage(?string $imageData, string $folder, string $prefix = 'img'): ?string
    {
        if (empty($imageData)) {
            return null;
        }

        // Si es base64, guardarlo en filesystem
        if (self::isBase64Image($imageData)) {
            return self::saveBase64Image($imageData, $folder, $prefix);
        }

        $path = self::normalizeStoredPath($imageData);

        if ($path === null) {
            \Log::warning('Ruta de imagen rechazada', ['folder' => $folder]);
        }

        return $path;
    }
}

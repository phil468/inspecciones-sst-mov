<?php

namespace App\Console\Commands;

use App\Helpers\ImageHelper;
use Illuminate\Console\Command;
use Illuminate\Support\Facades\Storage;

class MakePhotosPrivate extends Command
{
    protected $signature = 'photos:make-private {--dry-run : Solo mostrar qué se movería}';

    protected $description = 'Mueve las fotos de inspecciones del disco público al disco privado';

    public function handle(): int
    {
        $publico = Storage::disk('public');
        $privado = Storage::disk(ImageHelper::DISK);
        $movidas = 0;
        $omitidas = 0;

        foreach ($publico->allFiles('inspecciones') as $archivo) {
            if (!preg_match('/\.(jpe?g|png|webp)$/i', $archivo)) {
                continue;
            }

            if ($privado->exists($archivo)) {
                $this->warn("Ya existe en el disco privado, no se movió: {$archivo}");
                $omitidas++;
                continue;
            }

            if (!$this->option('dry-run')) {
                $privado->put($archivo, $publico->get($archivo));
                $publico->delete($archivo);
            }

            $movidas++;
        }

        $accion = $this->option('dry-run') ? 'Se moverían' : 'Se movieron';
        $this->info("{$accion} {$movidas} fotos. Omitidas: {$omitidas}.");

        return self::SUCCESS;
    }
}

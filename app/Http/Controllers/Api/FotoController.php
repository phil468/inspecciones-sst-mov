<?php

namespace App\Http\Controllers\Api;

use App\Helpers\ImageHelper;
use App\Http\Controllers\Controller;
use App\Models\Inspeccion;
use App\Models\ResultadoInspeccion;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\Storage;

class FotoController extends Controller
{
    /**
     * Entrega una foto solo a quien puede ver la inspección a la que pertenece.
     *
     * Responde 404 también cuando falta el acceso, para no revelar qué fotos existen.
     */
    public function show(Request $request)
    {
        $path = is_string($request->query('path'))
            ? ImageHelper::normalizeStoredPath($request->query('path'))
            : null;

        $resultado = $path === null ? null : ResultadoInspeccion::where('registro_fotografico_inicial', $path)
            ->orWhere('registro_fotografico_final', $path)
            ->first();

        $disco = Storage::disk(ImageHelper::DISK);

        if (
            !$resultado
            || !Inspeccion::visiblePara($request->user())->whereKey($resultado->inspeccion_id)->exists()
            || !$disco->exists($path)
        ) {
            return response()->json(['success' => false, 'message' => 'Foto no encontrada'], 404);
        }

        return response()->file($disco->path($path), [
            'Cache-Control' => 'private, max-age=3600',
            'X-Content-Type-Options' => 'nosniff',
        ]);
    }
}

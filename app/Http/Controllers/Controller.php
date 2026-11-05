<?php

namespace App\Http\Controllers;

use Illuminate\Foundation\Auth\Access\AuthorizesRequests;
use Illuminate\Foundation\Validation\ValidatesRequests;
use Illuminate\Routing\Controller as BaseController;

class Controller extends BaseController
{
    use AuthorizesRequests, ValidatesRequests;

    /**
     * Registra el fallo y solo devuelve su detalle con APP_DEBUG activo.
     */
    protected function detalleError(\Throwable $e): ?string
    {
        report($e);

        return config('app.debug') ? $e->getMessage() : null;
    }
}

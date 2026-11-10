<?php

namespace App\Http\Controllers\Api;

use App\Helpers\ImageHelper;
use App\Http\Controllers\Controller;
use App\Models\Inspeccion;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\Validator;
use Illuminate\Support\Facades\Storage;
use Illuminate\Support\Facades\File;
use Illuminate\Support\Str;
use Carbon\Carbon;
use PhpOffice\PhpSpreadsheet\Cell\DataType;
use PhpOffice\PhpSpreadsheet\IOFactory;
use PhpOffice\PhpSpreadsheet\Writer\Xlsx;
use PhpOffice\PhpSpreadsheet\Worksheet\Drawing;

class InspeccionController extends Controller
{
    /**
     * Listar inspecciones del usuario autenticado
     */
    public function index(Request $request)
    {
        $user = $request->user();
        $query = Inspeccion::query();

        // Filtrar por usuario autenticado
        $query->porUsuario($user->id);

        // Filtrar por estado de sincronización
        if ($request->has('synced')) {
            if ($request->boolean('synced')) {
                $query->sincronizado();
            } else {
                $query->pendienteSincronizacion();
            }
        }

        // Filtrar por empresa
        if ($request->filled('empresa_id')) {
            $query->porEmpresa($request->empresa_id);
        }

        // Filtrar por área
        if ($request->filled('area_id')) {
            $query->porArea($request->area_id);
        }

        // Filtrar por rango de fechas
        if ($request->filled('fecha_inicio')) {
            $fechaFin = $request->fecha_fin ?? $request->fecha_inicio;
            $query->porFecha($request->fecha_inicio, $fechaFin);
        }

        // Incluir relaciones
        $query->conRelaciones();

        // Ordenar por más reciente
        $query->latest('created_at');

        // Paginación
        $perPage = $request->input('per_page', 50);
        $inspecciones = $query->paginate($perPage);

        return response()->json([
            'success' => true,
            'data' => $inspecciones->items(),
            'pagination' => [
                'total' => $inspecciones->total(),
                'per_page' => $inspecciones->perPage(),
                'current_page' => $inspecciones->currentPage(),
                'last_page' => $inspecciones->lastPage(),
            ],
        ]);
    }

    /**
     * Crear nueva inspección (online u offline)
     */
    public function store(Request $request)
    {
        $user = $request->user();

        $validator = Validator::make($request->all(), [
            'local_id' => 'nullable|string|uuid',
            'empresa_id' => 'required|exists:empresas,id',
            'area_id' => 'required|exists:areas,id',
            'tipo_inspeccion' => 'required|in:Planeada,No Planeada,Otro',
            'fundo_id' => 'nullable|exists:fundos,id',
            'tipo_inspeccion_otro' => 'nullable|string|max:250',
            'vigencia_desde' => 'nullable|date',
            'vigencia_hasta' => 'nullable|date|after_or_equal:vigencia_desde',
            'razon_social' => 'nullable|string|max:250',
            'ruc' => 'nullable|string|max:11',
            'domicilio' => 'nullable|string',
            'actividad_economica' => 'nullable|string|max:250',
            'zona_inspeccionada' => 'nullable|string',
            'numero_registro' => 'nullable|string|max:100',
            'fecha_inspeccion' => 'nullable|date',
            'hora_inspeccion' => 'nullable|date_format:H:i:s',
            'comentario' => 'nullable|string',
            'objetivo' => 'nullable|string',
            'descripcion_causa' => 'nullable|string',
            'conclusiones_recomendaciones' => 'nullable|string',
        ]);

        if ($validator->fails()) {
            return response()->json([
                'success' => false,
                'errors' => $validator->errors(),
            ], 422);
        }

        $data = $validator->validated();
        $data['user_id'] = $user->id;

        // Si viene de sincronización offline, verificar que no exista ya por local_id
        if (isset($data['local_id'])) {
            $existente = Inspeccion::where('local_id', $data['local_id'])->first();
            if ($existente) {
                return response()->json([
                    'success' => true,
                    'message' => 'Inspección ya existe (sincronizada previamente)',
                    'data' => $existente->load(['empresa', 'area']),
                ], 200);
            }
        }

        // Si es creación desde el servidor, marcar como sincronizado
        if (!$request->has('local_id')) {
            $data['synced'] = true;
            $data['synced_at'] = now();
        }

        $inspeccion = Inspeccion::create($data);
        $inspeccion->load(['empresa', 'area']);

        return response()->json([
            'success' => true,
            'message' => 'Inspección creada exitosamente',
            'data' => $inspeccion,
        ], 201);
    }

    /**
     * Mostrar una inspección específica
     */
    public function show(Request $request, string $id)
    {
        $user = $request->user();
        
        $inspeccion = Inspeccion::conRelaciones()
            ->where('id', $id)
            ->first();

        if (!$inspeccion) {
            return response()->json([
                'success' => false,
                'message' => 'Inspección no encontrada',
            ], 404);
        }

        // Verificar permisos: creador, inspector o personal asignado
        $personalId = $user->personal_id;
        $esCreador = $inspeccion->user_id === $user->id;
        $esInspector = $inspeccion->inspectores->contains('id', $personalId);
        $esAsignado = $inspeccion->resultados->contains(function ($resultado) use ($personalId) {
            return $resultado->responsable_id === $personalId ||
                   $resultado->visores->contains('id', $personalId) ||
                   $resultado->responsablesLevantamiento->contains('id', $personalId);
        });
        $esAdmin = $user->hasRole('Administrador');

        if (!$esCreador && !$esInspector && !$esAsignado && !$esAdmin) {
            return response()->json([
                'success' => false,
                'message' => 'No tienes permiso para ver esta inspección',
            ], 403);
        }

        return response()->json([
            'success' => true,
            'data' => $inspeccion,
        ]);
    }

    /**
     * Actualizar una inspección
     */
    public function update(Request $request, string $id)
    {
        $user = $request->user();
        
        $inspeccion = Inspeccion::find($id);

        if (!$inspeccion) {
            return response()->json([
                'success' => false,
                'message' => 'Inspección no encontrada',
            ], 404);
        }

        // Verificar que la inspección pertenezca al usuario
        if ($inspeccion->user_id !== $user->id) {
            return response()->json([
                'success' => false,
                'message' => 'No tienes permiso para editar esta inspección',
            ], 403);
        }

        $validator = Validator::make($request->all(), [
            'empresa_id' => 'sometimes|required|exists:empresas,id',
            'fundo_id' => 'nullable|exists:fundos,id',
            'area_id' => 'sometimes|required|exists:areas,id',
            'tipo_inspeccion' => 'sometimes|required|in:Planeada,No Planeada,Otro',
            'tipo_inspeccion_otro' => 'nullable|string|max:250',
            'vigencia_desde' => 'nullable|date',
            'vigencia_hasta' => 'nullable|date',
            'razon_social' => 'nullable|string|max:250',
            'ruc' => 'nullable|string|max:11',
            'domicilio' => 'nullable|string',
            'actividad_economica' => 'nullable|string|max:250',
            'zona_inspeccionada' => 'nullable|string',
            'numero_registro' => 'nullable|string|max:100',
            'fecha_inspeccion' => 'nullable|date',
            'hora_inspeccion' => 'nullable|date_format:H:i:s',
            'comentario' => 'nullable|string',
            'objetivo' => 'nullable|string',
            'descripcion_causa' => 'nullable|string',
            'conclusiones_recomendaciones' => 'nullable|string',
        ]);

        if ($validator->fails()) {
            return response()->json([
                'success' => false,
                'errors' => $validator->errors(),
            ], 422);
        }

        $inspeccion->update($validator->validated());
        $inspeccion->load(['empresa', 'area']);

        return response()->json([
            'success' => true,
            'message' => 'Inspección actualizada exitosamente',
            'data' => $inspeccion,
        ]);
    }

    /**
     * Eliminar (soft delete) una inspección
     */
    public function destroy(Request $request, string $id)
    {
        $user = $request->user();
        
        $inspeccion = Inspeccion::find($id);

        if (!$inspeccion) {
            return response()->json([
                'success' => false,
                'message' => 'Inspección no encontrada',
            ], 404);
        }

        // Verificar que la inspección pertenezca al usuario
        if ($inspeccion->user_id !== $user->id) {
            return response()->json([
                'success' => false,
                'message' => 'No tienes permiso para eliminar esta inspección',
            ], 403);
        }

        $inspeccion->delete();

        return response()->json([
            'success' => true,
            'message' => 'Inspección eliminada exitosamente',
        ]);
    }

    /**
     * Descargar plantilla Excel para una inspección (rellenada con datos)
     *
     * Posiciones del template (public/template_inspeccion.xlsx):
     *   B8       = N° Registro
     *   A12      = Razón social      D12 = RUC      F12 = Domicilio      I12 = Actividad económica
     *   A14      = Área              B14 = Zona      D14 = Fecha         G14 = Resp. Área   J14 = Resp. Inspección
     *   A17      = Hora              D17 = Planeada(X)  F17 = No Planeada(X)  I17 = Otro
     *   A19:K20  = Objetivo
     *   Row 22   = Headers resultados
     *   Row 23   = Primera fila de datos de resultados (insertar aquí)
     *   A25:K25  = Header "DESCRIPCIÓN DE LA CAUSA..."
     *   A26:K27  = Datos descripción causa
     *   A28:K28  = Header "CONCLUSIONES Y RECOMENDACIONES"
     *   A29:K30  = Datos conclusiones
     *   A31      = Header "ADJUNTAR:"
     *   A32:K32  = Datos adjuntar/comentario
     *   A33:K33  = Header "RESPONSABLE DEL REGISTRO"
     *   Row 34   = Nombre / Cargo / Fecha / Firma (fila existente para llenar)
     */
    public function downloadTemplate(Request $request, string $local_id)
    {
        try {
            $inspeccion = Inspeccion::visiblePara($request->user())->with([
                'empresa',
                'area',
                'areas',
                'inspectores.cargo',
                'responsablesArea.personal',
                'responsablesArea.area',
                'resultados.responsable.cargo',
                'resultados.visores',
                'resultados.responsablesLevantamiento',
                'responsableRegistro.personal.cargo',
            ])->where('local_id', $local_id)->first();
            
            if (!$inspeccion) {
                return response()->json([
                    'success' => false,
                    'message' => 'Inspección no encontrada',
                ], 404);
            }

            \Log::info("downloadTemplate: local_id={$local_id}, id={$inspeccion->id}, resultados=" . $inspeccion->resultados->count() . ", inspectores=" . $inspeccion->inspectores->count());

            $templatePath = public_path('inspecciones_internas.xlsx');

            if (!File::exists($templatePath)) {
                return response()->json([
                    'success' => false,
                    'message' => 'Plantilla no encontrada en el servidor',
                ], 404);
            }

            $filename = 'inspeccion_' . ($inspeccion->numero_registro ?? $inspeccion->id) . '.xlsx';

            // Todo valor se escribe como texto: un "=..." recibido de un dispositivo no debe
            // convertirse en una fórmula que Excel ejecute al abrir el archivo.
            $spreadsheet = IOFactory::load($templatePath);
            $sheet = $spreadsheet->getActiveSheet();

            // =====================================================
            // 1) ENCABEZADO - N° REGISTRO (B8)
            // =====================================================
            $sheet->setCellValueExplicit('B8', (string) ($inspeccion->numero_registro ?? ''), DataType::TYPE_STRING);

            // =====================================================
            // 2) DATOS DEL EMPLEADOR (fila 12)
            //    A=Razón Social, D=RUC, E=Domicilio, H=Actividad Económica
            // =====================================================
            $sheet->setCellValueExplicit('A12', (string) ($inspeccion->razon_social ?? optional($inspeccion->empresa)->razon_social ?? ''), DataType::TYPE_STRING);
            $sheet->setCellValueExplicit('D12', (string) ($inspeccion->ruc ?? optional($inspeccion->empresa)->ruc ?? ''), DataType::TYPE_STRING);
            // F12 e I12 son las celdas visibles: E12 y H12 quedan ocultas dentro de D12:E12 y F12:H12.
            $sheet->setCellValueExplicit('F12', (string) ($inspeccion->domicilio ?? optional($inspeccion->empresa)->domicilio ?? ''), DataType::TYPE_STRING);
            $sheet->setCellValueExplicit('I12', (string) ($inspeccion->actividad_economica ?? optional($inspeccion->empresa)->actividad_economica ?? ''), DataType::TYPE_STRING);

            // =====================================================
            // 3) DATOS DE LA INSPECCIÓN (fila 14)
            //    A=Área, D=Fecha, G=Resp. Área, J=Resp. Inspección
            // =====================================================
            $areasNames = $inspeccion->areas->pluck('name')->implode(', ');
            if (empty($areasNames) && $inspeccion->area) {
                $areasNames = $inspeccion->area->name;
            }
            $sheet->setCellValueExplicit('A14', (string) ($areasNames), DataType::TYPE_STRING);

            if ($inspeccion->fecha_hora_inspeccion) {
                $sheet->setCellValueExplicit('D14', (string) (Carbon::parse($inspeccion->fecha_hora_inspeccion)->format('d/m/Y')), DataType::TYPE_STRING);
            }

            // Responsables de área, se saca de los resultados.responsable, pero no se deben repetir los nombres de los responsables
            $respAreaNames = $inspeccion->resultados->map(function ($ra) {
                return optional($ra->responsable)->name ?? '';
            })->unique()->filter()->implode(', ');
            $sheet->setCellValueExplicit('G14', (string) ($respAreaNames), DataType::TYPE_STRING);

            // Inspectores
            $inspectoresNames = $inspeccion->inspectores->map(function ($i) {
                return $i->name ?? trim("{$i->apellido_paterno} {$i->apellido_materno} {$i->nombres}");
            })->filter()->implode(', ');
            $sheet->setCellValueExplicit('J14', (string) ($inspectoresNames), DataType::TYPE_STRING);

            // =====================================================
            // 4) HORA Y TIPO DE INSPECCIÓN (fila 17)
            // =====================================================
            if ($inspeccion->fecha_hora_inspeccion) {
                $sheet->setCellValueExplicit('A17', (string) (Carbon::parse($inspeccion->fecha_hora_inspeccion)->format('h:i A')), DataType::TYPE_STRING);
            }

            if ($inspeccion->tipo_inspeccion == 'Otro') {
                $sheet->setCellValueExplicit('I17', (string) ($inspeccion->tipo_inspeccion_otro ?? ''), DataType::TYPE_STRING);
            } elseif ($inspeccion->tipo_inspeccion == 'Planeada') {
                $sheet->setCellValueExplicit('D17', (string) ('X'), DataType::TYPE_STRING);
            } elseif ($inspeccion->tipo_inspeccion == 'No Planeada') {
                $sheet->setCellValueExplicit('F17', (string) ('X'), DataType::TYPE_STRING);
            }

            // =====================================================
            // 5) TEXTOS DESCRIPTIVOS
            //    Se llenan ANTES de insertar filas de resultados
            //    porque insertNewRowBefore desplaza las celdas automáticamente.
            //    Nuevo formato: A19=Objetivo, A29=Descripción causa,
            //    A32=Conclusiones y recomendaciones
            // =====================================================
            $sheet->setCellValueExplicit('A19', (string) ($inspeccion->objetivo ?? ''), DataType::TYPE_STRING);
            $sheet->setCellValueExplicit('A29', (string) ($inspeccion->descripcion_causa ?? ''), DataType::TYPE_STRING);
            $sheet->setCellValueExplicit('A32', (string) ($inspeccion->conclusiones_recomendaciones ?? ''), DataType::TYPE_STRING);

            // =====================================================
            // 6) RESPONSABLE DEL REGISTRO (filas 37-39)
            //    El nuevo template tiene 3 filas pre-construidas:
            //    A="Nombre:" D="Cargo:" H="Fecha:" J="Firma:"
            //    Si hay más de 3 inspectores, se insertan filas adicionales.
            // =====================================================
            $inspectoresCollection = $inspeccion->inspectores;
            $firstRow = 37;
            $templateRows = 1; // filas pre-construidas: 37, 38, 39

            if ($inspectoresCollection->isNotEmpty()) {
                foreach ($inspectoresCollection as $idx => $inspector) {
                    $currentRow = $firstRow + $idx;

                    // Insertar fila nueva para inspectores que excedan las 3 filas del template
                    if ($idx >= $templateRows) {
                        $sheet->insertNewRowBefore($currentRow, 1);
                    }

                    $personalName = trim("{$inspector->apellido_paterno} {$inspector->apellido_materno}, {$inspector->nombres}");
                    $cargoName = ($inspector->cargo_name) ?? '';
                    $fechaFirma = $inspector->pivot->fecha_firma
                        ? Carbon::parse($inspector->pivot->fecha_firma)->format('d/m/Y')
                        : '';

                    $sheet->setCellValueExplicit("A{$currentRow}", (string) ("Nombre: {$personalName}"), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit("E{$currentRow}", (string) ("Cargo: {$cargoName}"), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit("H{$currentRow}", (string) ("Fecha: {$fechaFirma}"), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit("J{$currentRow}", (string) ('Firma: '), DataType::TYPE_STRING);
                    // agregar tamaño de fila para la firma digital
                    $sheet->getRowDimension($currentRow)->setRowHeight(51);
                    // hacer que la sección imprimible de la pagina sea hasta esta ultima firma
                    $sheet->getPageSetup()->setPrintArea("A1:K{$currentRow}");

                    // Firma digital (base64)
                    if ($inspector->pivot->firma_digital) {
                        try {
                            $firmaPath = $this->resolveImagePath($inspector->pivot->firma_digital);
                            if ($firmaPath && file_exists($firmaPath)) {
                                $drawing = new Drawing();
                                $drawing->setName('Firma Inspector ' . ($idx + 1));
                                $drawing->setDescription('Firma Inspector');
                                $drawing->setPath($firmaPath);
                                $drawing->setCoordinates("K{$currentRow}");
                                $drawing->setHeight(70);
                                $drawing->setWorksheet($sheet);
                            }
                        } catch (\Throwable $e) {
                            \Log::warning("Error al insertar firma inspector #{$inspector->id}: {$e->getMessage()}");
                        }
                    }
                }
            } else {
                // Fallback: usar responsable de registro si no hay inspectores
                $responsableRegistro = $inspeccion->responsableRegistro;
                if ($responsableRegistro) {
                    $personalName = optional($responsableRegistro->personal)->name ?? '';
                    $cargoName = optional(optional($responsableRegistro->personal)->cargo)->name ?? '';
                    $fechaFirma = $responsableRegistro->fecha_firma
                        ? Carbon::parse($responsableRegistro->fecha_firma)->format('d/m/Y')
                        : '';

                    $sheet->setCellValueExplicit('A37', (string) ("Nombre: {$personalName}"), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit('D37', (string) ("Cargo: {$cargoName}"), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit('H37', (string) ("Fecha: {$fechaFirma}"), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit('J37', (string) ('Firma: '), DataType::TYPE_STRING);

                    if ($responsableRegistro->firma_digital) {
                        try {
                            $firmaPath = $this->resolveImagePath($responsableRegistro->firma_digital);
                            if ($firmaPath && file_exists($firmaPath)) {
                                $drawing = new Drawing();
                                $drawing->setName('Firma');
                                $drawing->setDescription('Firma');
                                $drawing->setPath($firmaPath);
                                $drawing->setCoordinates('K37');
                                $drawing->setHeight(70);
                                $drawing->setWorksheet($sheet);
                            }
                        } catch (\Throwable $e) {
                            \Log::warning("Error al insertar firma: {$e->getMessage()}");
                        }
                    }
                }
            }

            // =====================================================
            // 7) RESULTADOS DE LA INSPECCIÓN (insertar desde fila 24)
            //    Fila 22 = headers. Filas 23-26 = filas vacías del template.
            //    Columnas del nuevo formato:
            //    A-B: Descripción | C: Foto inicial | D: Nivel riesgo
            //    E: Acción | F: Responsable | G: Cargo | H: Estado
            //    I: Fecha cierre | J: Foto final (levantamiento)
            // =====================================================
            $numResultados = $inspeccion->resultados->count();
            if ($numResultados > 0) {
                $row = 24;
                foreach ($inspeccion->resultados as $resultado) {
                    $sheet->insertNewRowBefore($row, 1);
                    $sheet->getRowDimension($row)->setRowHeight(150);

                    $sheet->setCellValueExplicit("A{$row}", (string) ($resultado->descripcion ?? ''), DataType::TYPE_STRING);
                    $sheet->mergeCells("A{$row}:B{$row}");
                    $sheet->mergeCells("C{$row}:D{$row}");
                    $sheet->setCellValueExplicit("E{$row}", (string) ($resultado->nivel_riesgo ?? ''), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit("F{$row}", (string) ($resultado->accion_tomar ?? ''), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit("G{$row}", (string) (optional($resultado->responsable)->name ?? ''), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit("H{$row}", (string) (optional(optional($resultado->responsable)->cargo)->name ?? ''), DataType::TYPE_STRING);
                    $sheet->setCellValueExplicit("I{$row}", (string) ($resultado->estado ?? ''), DataType::TYPE_STRING);
                    $sheet->setCellValue("J{$row}", $resultado->fecha_cierre
                        ? Carbon::parse($resultado->fecha_cierre)->format('d/m/Y')
                        : '');

                    // Foto inicial (registro fotográfico) → columna C
                    if ($resultado->registro_fotografico_inicial) {
                        try {
                            $fotoInicialPath = $this->resolveImagePath($resultado->registro_fotografico_inicial);
                            if ($fotoInicialPath && file_exists($fotoInicialPath)) {
                                $drawing = new Drawing();
                                $drawing->setName('Registro Inicial');
                                $drawing->setDescription('Foto inicial');
                                $drawing->setPath($fotoInicialPath);
                                $drawing->setCoordinates("C{$row}");
                                $drawing->setOffsetX(1);
                                $drawing->setOffsetY(1);
                                $drawing->setHeight(195);
                                $drawing->setWorksheet($sheet);
                            }
                        } catch (\Throwable $e) {
                            \Log::warning("Error foto inicial resultado #{$resultado->id}: {$e->getMessage()}");
                        }
                    }

                    // Foto final (levantamiento ejecutado) → columna J
                    if ($resultado->registro_fotografico_final) {
                        try {
                            $fotoFinalPath = $this->resolveImagePath($resultado->registro_fotografico_final);
                            if ($fotoFinalPath && file_exists($fotoFinalPath)) {
                                $drawing = new Drawing();
                                $drawing->setName('Levantamiento');
                                $drawing->setDescription('Levantamiento Ejecutado');
                                $drawing->setPath($fotoFinalPath);
                                $drawing->setCoordinates("K{$row}");
                                $drawing->setOffsetX(1);
                                $drawing->setOffsetY(1);
                                $drawing->setHeight(195);
                                $drawing->setWorksheet($sheet);
                            }
                        } catch (\Throwable $e) {
                            \Log::warning("Error foto final resultado #{$resultado->id}: {$e->getMessage()}");
                        }
                    }

                    $row++;
                }

                // Limpiar las 4 filas vacías originales del template (23-26)
                // Las filas 24, 25, 26 fueron empujadas a $row, $row+1, $row+2
                // La fila 23 sigue en su posición original
                for ($i = 3; $i >= 0; $i--) {
                    $sheet->removeRow($row + $i);
                }
                $sheet->removeRow(23);
            }

            // Guardar en un archivo temporal
            $tempFile = sys_get_temp_dir() . DIRECTORY_SEPARATOR . Str::random(12) . '.xlsx';
            $writer = new Xlsx($spreadsheet);
            $writer->save($tempFile);

            \Log::info("downloadTemplate: archivo generado exitosamente para {$inspeccion->local_id}");

            return response()->download($tempFile, $filename)->deleteFileAfterSend(true);
        } catch (\Throwable $e) {
            \Log::error('Error en downloadTemplate: ' . $e->getMessage() . ' | ' . $e->getTraceAsString());
            return response()->json([
                'success' => false,
                'message' => 'Error al generar/descargar la plantilla',
                'error' => $this->detalleError($e),
            ], 500);
        }
    }

    /**
     * Resolver la ruta de una imagen para insertar en Excel.
     * 
     * Soporta:
     *  - Rutas relativas al disco 'public' de Laravel (ej: inspecciones/fotos_iniciales/inicial_abc.jpg)
     *    → guardadas por ImageHelper::processImage() via Storage::disk(ImageHelper::DISK)->put()
     *  - Rutas con prefijo /storage/ y URLs de este mismo servidor
     *  - Strings base64 (data:image/...)
     *
     * Los valores vienen del cliente: nunca se descargan URLs externas ni se abren
     * rutas absolutas.
     *
     * @return string|null Ruta absoluta del archivo de imagen en disco, o null si no se pudo resolver.
     */
    private function resolveImagePath(string $imageValue): ?string
    {
        try {
            $imageValue = trim($imageValue);
            if (empty($imageValue)) {
                return null;
            }

            // ── 1) Archivo del disco de fotos ──
            $relative = ImageHelper::normalizeStoredPath($imageValue);

            if ($relative !== null) {
                if (Storage::disk(ImageHelper::DISK)->exists($relative)) {
                    return Storage::disk(ImageHelper::DISK)->path($relative);
                }

                \Log::warning("resolveImagePath: ruta no encontrada en disco de fotos: {$relative}");
                return null;
            }

            // ── 2) Base64 (firmas y fotos sin migrar) ──
            if (ImageHelper::isBase64Image($imageValue)) {
                $image = ImageHelper::decodeBase64Image($imageValue);

                if ($image === null) {
                    return null;
                }

                $filePath = sys_get_temp_dir() . DIRECTORY_SEPARATOR . 'img_' . uniqid() . '.' . $image['extension'];
                file_put_contents($filePath, $image['bytes']);

                return file_exists($filePath) ? $filePath : null;
            }

            \Log::warning("resolveImagePath: no se pudo resolver la imagen: " . Str::limit($imageValue, 100));
            return null;
        } catch (\Throwable $e) {
            \Log::warning("resolveImagePath: error al procesar imagen: {$e->getMessage()}");
            return null;
        }
    }
}

<?php

namespace Database\Seeders;

use App\Models\{Area, Cargo, Empresa, Personal, TipoDePuesto};
use Illuminate\Database\Seeder;
use Illuminate\Support\Facades\DB;

class PersonalDemoSeeder extends Seeder
{
    /** Datos ficticios. Ejecutar: php artisan db:seed --class=PersonalDemoSeeder */
    public function run(): void
    {
        DB::transaction(function () {
            $empresa = Empresa::where('ruc', '20100172543')->firstOrFail();
            $areas = [];
            foreach (['Seguridad y Salud Ocupacional', 'Operaciones', 'Administración'] as $nombre) {
                $areas[$nombre] = Area::firstOrCreate(
                    ['empresa_id' => $empresa->id, 'name' => $nombre], ['activo' => true]
                );
            }

            // Superiores primero para resolver las referencias sin IDs fijos.
            $puestos = [
                'gerente' => ['Gerente de sede (Demo)', 'Gerencia de Línea', null],
                'jefe_sst' => ['Jefe de SST (Demo)', 'Jefatura I', 'gerente'],
                'jefe_operaciones' => ['Jefe de operaciones (Demo)', 'Jefatura I', 'gerente'],
                'jefe_administracion' => ['Jefe de administración (Demo)', 'Jefatura I', 'gerente'],
                'inspector' => ['Inspector de SST (Demo)', 'Supervisor', 'jefe_sst'],
                'supervisor' => ['Supervisor de campo (Demo)', 'Supervisor', 'jefe_operaciones'],
                'tecnico' => ['Técnico de mantenimiento (Demo)', 'Técnico', 'supervisor'],
                'auxiliar' => ['Auxiliar de campo (Demo)', 'Auxiliar', 'supervisor'],
            ];
            $cargos = [];
            foreach ($puestos as $clave => [$nombre, $tipo, $superior]) {
                $tipoDePuesto = TipoDePuesto::where('name', $tipo)->firstOrFail();
                $cargos[$clave] = Cargo::firstOrCreate(
                    ['empresa_id' => $empresa->id, 'name' => $nombre],
                    [
                        'tipo_de_puesto_id' => $tipoDePuesto->id,
                        'reporta_a' => $superior ? $cargos[$superior]->id : null,
                        'estado' => true,
                    ]
                );
            }

            // DNI ficticios y correos sin entrega; no crea cuentas de acceso.
            $filas = [
                ['DEMO-001', 'Roberto', 'Salazar', 'Vega', 'gerente', 'Administración', null, false],
                ['DEMO-002', 'Patricia', 'Torres', 'Ríos', 'jefe_sst', 'Seguridad y Salud Ocupacional', 'DEMO-001', true],
                ['DEMO-003', 'Miguel', 'Herrera', 'Soto', 'jefe_operaciones', 'Operaciones', 'DEMO-001', false],
                ['DEMO-004', 'Lucía', 'Medina', 'Castro', 'jefe_administracion', 'Administración', 'DEMO-001', false],
                ['DEMO-005', 'Ana', 'García', 'Flores', 'inspector', 'Seguridad y Salud Ocupacional', 'DEMO-002', true],
                ['DEMO-006', 'Carlos', 'López', 'Díaz', 'inspector', 'Seguridad y Salud Ocupacional', 'DEMO-002', true],
                ['DEMO-007', 'Jorge', 'Ramírez', 'Paz', 'supervisor', 'Operaciones', 'DEMO-003', false],
                ['DEMO-008', 'Elena', 'Vargas', 'León', 'tecnico', 'Operaciones', 'DEMO-007', false],
                ['DEMO-009', 'Luis', 'Mendoza', 'Ruiz', 'auxiliar', 'Operaciones', 'DEMO-007', false],
                ['DEMO-010', 'Rosa', 'Paredes', 'Cruz', 'auxiliar', 'Operaciones', 'DEMO-007', false],
            ];
            $personal = [];
            foreach ($filas as [$dni, $nombres, $paterno, $materno, $cargo, $area, $superior, $inspector]) {
                $personal[$dni] = Personal::firstOrCreate(
                    ['dni' => $dni],
                    [
                        'nombres' => $nombres,
                        'apellido_paterno' => $paterno,
                        'apellido_materno' => $materno,
                        'empresa_id' => $empresa->id,
                        'area_id' => $areas[$area]->id,
                        'cargo_id' => $cargos[$cargo]->id,
                        'reporta_a' => $superior ? $personal[$superior]->id : null,
                        'correo_empresa' => strtolower($dni) . '@example.invalid',
                        'fecha_ingreso' => '2026-01-05',
                        'estado' => true,
                        'cesado' => false,
                        'importado' => false,
                        'seleccionado' => true,
                        'inspector' => $inspector,
                    ]
                );
            }
        });

        $this->command->info('Demo lista: 10 personas, 8 cargos y 3 inspectores. Los registros existentes se conservan.');
    }
}

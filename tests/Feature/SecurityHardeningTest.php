<?php

namespace Tests\Feature;

use App\Helpers\ImageHelper;
use App\Http\Controllers\Api\InspeccionController;
use App\Http\Controllers\Api\SyncController;
use App\Models\Inspeccion;
use App\Models\Permission;
use App\Models\Personal;
use App\Models\ResultadoInspeccion;
use App\Models\Role;
use App\Models\User;
use Database\Seeders\UsersSeeder;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\Hash;
use Illuminate\Support\Facades\Schema;
use Illuminate\Support\Facades\Storage;
use Illuminate\Support\Str;
use Laravel\Sanctum\Sanctum;
use ReflectionMethod;
use Tests\TestCase;

/**
 * Usa un esquema mínimo en SQLite en memoria: las migraciones del proyecto
 * necesitan doctrine/dbal y estas pruebas nunca deben tocar la base local.
 */
class SecurityHardeningTest extends TestCase
{
    private const PNG = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=';

    protected function setUp(): void
    {
        parent::setUp();

        $this->assertSame('sqlite', config('database.default'));

        Schema::create('users', function (Blueprint $table) {
            $table->id();
            $table->foreignId('personal_id')->nullable();
            $table->string('name');
            $table->string('email')->unique();
            $table->string('microsoft_id')->nullable();
            $table->string('avatar')->nullable();
            $table->boolean('activo')->default(true);
            $table->string('password');
            $table->rememberToken();
            $table->timestamps();
        });
        Schema::create('personal_access_tokens', function (Blueprint $table) {
            $table->id();
            $table->morphs('tokenable');
            $table->string('name');
            $table->string('token', 64)->unique();
            $table->text('abilities')->nullable();
            $table->timestamp('last_used_at')->nullable();
            $table->timestamp('expires_at')->nullable();
            $table->timestamps();
        });

        Schema::create('resultados_inspeccion', function (Blueprint $table) {
            $table->id();
            $table->string('local_id')->nullable();
            $table->foreignId('inspeccion_id');
            $table->string('registro_fotografico_inicial')->nullable();
            $table->string('registro_fotografico_final')->nullable();
            foreach (['inicial', 'final'] as $foto) {
                $table->string("foto_{$foto}_estado")->nullable();
                $table->string("foto_{$foto}_comentario")->nullable();
                $table->unsignedBigInteger("foto_{$foto}_aprobador_id")->nullable();
                $table->timestamp("foto_{$foto}_aprobada_at")->nullable();
            }
            $table->timestamps();
            $table->softDeletes();
        });

        Schema::create('roles', function (Blueprint $table) {
            $table->id();
            $table->string('name');
            $table->string('description')->nullable();
            $table->timestamps();
        });
        Schema::create('permissions', function (Blueprint $table) {
            $table->id();
            $table->string('name');
            $table->string('description')->nullable();
            $table->string('resource')->nullable();
            $table->string('action')->nullable();
            $table->timestamps();
        });
        Schema::create('user_role', function (Blueprint $table) {
            $table->id();
            $table->foreignId('user_id');
            $table->foreignId('role_id');
            $table->timestamps();
        });
        Schema::create('role_permission', function (Blueprint $table) {
            $table->id();
            $table->foreignId('role_id');
            $table->foreignId('permission_id');
            $table->timestamps();
        });
        Schema::create('personal', function (Blueprint $table) {
            $table->id();
            $table->string('dni');
            $table->string('name')->nullable();
            $table->string('nombres')->nullable();
            $table->string('apellido_paterno')->nullable();
            $table->string('apellido_materno')->nullable();
            $table->string('correo_empresa')->nullable();
            $table->timestamps();
            $table->softDeletes();
        });
        Schema::create('inspecciones', function (Blueprint $table) {
            $table->id();
            $table->string('local_id')->unique();
            $table->foreignId('user_id');
            $table->timestamp('server_updated_at')->nullable();
            $table->unsignedBigInteger('version')->default(1);
            foreach (['empresa_id', 'area_id', 'fundo_id'] as $column) {
                $table->unsignedBigInteger($column)->nullable();
            }
            foreach ([
                'tipo_inspeccion', 'tipo_inspeccion_otro', 'razon_social', 'ruc', 'domicilio',
                'actividad_economica', 'zona_inspeccionada', 'numero_registro', 'comentario',
                'objetivo', 'descripcion_causa', 'conclusiones_recomendaciones',
            ] as $column) {
                $table->string($column)->nullable();
            }
            foreach (['vigencia_desde', 'vigencia_hasta', 'fecha_hora_inspeccion', 'synced_at'] as $column) {
                $table->dateTime($column)->nullable();
            }
            $table->boolean('synced')->default(false);
            $table->timestamps();
            $table->softDeletes();
        });
    }

    private function userWith(array $permissions, array $attributes = []): User
    {
        $role = Role::create(['name' => 'Rol ' . Str::random(8)]);

        foreach ($permissions as $name) {
            $role->permissions()->attach(Permission::firstOrCreate(
                ['name' => $name],
                ['description' => $name, 'resource' => 'test', 'action' => 'test']
            )->id);
        }

        $user = User::create(array_merge([
            'name' => 'Usuario ' . Str::random(6),
            'email' => Str::random(10) . '@example.test',
            'password' => bcrypt('secret'),
            'activo' => true,
        ], $attributes));
        $user->roles()->attach($role->id);

        return $user;
    }

    private function personal(array $attributes = []): Personal
    {
        return Personal::forceCreate(array_merge([
            'dni' => (string) random_int(10000000, 99999999),
            'name' => 'Persona Prueba',
            'nombres' => 'Persona',
            'apellido_paterno' => 'Prueba',
            'apellido_materno' => 'Test',
        ], $attributes));
    }

    private function inspeccion(User $owner, array $attributes = []): Inspeccion
    {
        return Inspeccion::forceCreate(array_merge([
            'local_id' => (string) Str::uuid(),
            'user_id' => $owner->id,
            'tipo_inspeccion' => 'Planeada',
            'fecha_hora_inspeccion' => now(),
            'comentario' => 'original',
            'updated_at' => now()->subDay(),
        ], $attributes));
    }

    private function syncPayload(string $localId): array
    {
        return ['inspecciones' => [[
            'local_id' => $localId,
            'numero_registro' => 'REG-1',
            'tipo_inspeccion' => 'Planeada',
            'fecha_hora_inspeccion' => now()->toDateTimeString(),
            'comentario' => 'modificado',
            'updated_at' => now()->toISOString(),
        ]]];
    }

    public function test_el_contenido_decide_la_extension_y_no_el_cliente(): void
    {
        Storage::fake('fotos');

        $path = ImageHelper::saveBase64Image('data:image/php;base64,' . self::PNG, 'inspecciones', 'x');

        $this->assertStringEndsWith('.png', $path);
    }

    public function test_rechaza_contenido_que_no_es_imagen(): void
    {
        Storage::fake('fotos');

        $php = base64_encode('<?php echo "x"; ?>');

        $this->assertNull(ImageHelper::saveBase64Image("data:image/php;base64,{$php}", 'inspecciones'));
        $this->assertNull(ImageHelper::saveBase64Image("data:image/png;base64,{$php}", 'inspecciones'));
        $this->assertNull(ImageHelper::saveBase64Image('data:image/png;base64,%%%', 'inspecciones'));
        $this->assertSame([], Storage::disk('fotos')->allFiles());
    }

    public function test_solo_conserva_rutas_seguras(): void
    {
        config(['app.url' => 'https://api.example.test/base']);
        $foto = 'inspecciones/fotos_iniciales/inicial_abc-1.jpg';

        $this->assertSame($foto, ImageHelper::normalizeStoredPath($foto));
        $this->assertSame($foto, ImageHelper::normalizeStoredPath("/storage/{$foto}"));
        $this->assertSame($foto, ImageHelper::normalizeStoredPath("https://api.example.test/base/storage/{$foto}"));

        foreach ([
            'http://169.254.169.254/latest/x.jpg',
            "https://otro.example.test/storage/{$foto}",
            'C:/Windows/win.ini',
            '/etc/passwd',
            '../../.env',
            'inspecciones/../../.env.jpg',
            'inspecciones/shell.php',
        ] as $valor) {
            $this->assertNull(ImageHelper::normalizeStoredPath($valor), $valor);
        }
    }

    public function test_la_plantilla_no_abre_urls_ni_rutas_locales(): void
    {
        Storage::fake('fotos');
        Storage::disk('fotos')->put('inspecciones/foto.jpg', 'x');

        $resolver = new ReflectionMethod(InspeccionController::class, 'resolveImagePath');
        $resolver->setAccessible(true);
        $controller = app(InspeccionController::class);

        $this->assertNull($resolver->invoke($controller, 'http://169.254.169.254/x.jpg'));
        $this->assertNull($resolver->invoke($controller, base_path('composer.json')));
        $this->assertNull($resolver->invoke($controller, base_path('.env')));
        $this->assertNotNull($resolver->invoke($controller, 'inspecciones/foto.jpg'));

        $firma = $resolver->invoke($controller, 'data:image/png;base64,' . self::PNG);
        $this->assertFileExists($firma);
        unlink($firma);
    }

    public function test_sin_permiso_no_se_puede_eliminar_una_inspeccion(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        Sanctum::actingAs($this->userWith(['inspecciones.update']));

        $this->postJson('/api/v1/sync/inspecciones/delete', ['local_id' => $inspeccion->local_id])
            ->assertForbidden();

        $this->assertNotSoftDeleted($inspeccion);
    }

    public function test_con_permiso_se_puede_eliminar_una_inspeccion(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        Sanctum::actingAs($this->userWith(['inspecciones.delete']));

        $this->postJson('/api/v1/sync/inspecciones/delete', ['local_id' => $inspeccion->local_id])
            ->assertOk();

        $this->assertSoftDeleted($inspeccion);
    }

    public function test_sin_permiso_la_sincronizacion_no_sobrescribe(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        Sanctum::actingAs($this->userWith(['mis-inspecciones.view']));

        $this->postJson('/api/v1/sync/inspecciones', $this->syncPayload($inspeccion->local_id))
            ->assertOk()
            ->assertJsonPath('data.errores.0.forbidden', true);

        $this->assertSame('original', $inspeccion->fresh()->comentario);
    }

    public function test_sin_permiso_la_sincronizacion_no_restaura_eliminadas(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        $inspeccion->delete();
        Sanctum::actingAs($this->userWith(['mis-inspecciones.view']));

        $this->postJson('/api/v1/sync/inspecciones', $this->syncPayload($inspeccion->local_id))->assertOk();

        $this->assertSoftDeleted($inspeccion);
    }

    public function test_sin_permiso_la_sincronizacion_no_crea(): void
    {
        $localId = (string) Str::uuid();
        Sanctum::actingAs($this->userWith(['inspecciones.update']));

        $this->postJson('/api/v1/sync/inspecciones', $this->syncPayload($localId))
            ->assertOk()
            ->assertJsonPath('data.errores.0.forbidden', true);

        $this->assertDatabaseMissing('inspecciones', ['local_id' => $localId]);
    }

    public function test_con_permiso_la_sincronizacion_actualiza_y_crea(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        $nueva = (string) Str::uuid();
        Sanctum::actingAs($this->userWith(['inspecciones.create', 'inspecciones.update']));

        $this->postJson('/api/v1/sync/inspecciones', $this->syncPayload($inspeccion->local_id))->assertOk();
        $this->postJson('/api/v1/sync/inspecciones', $this->syncPayload($nueva))->assertOk();

        $this->assertSame('modificado', $inspeccion->fresh()->comentario);
        $this->assertDatabaseHas('inspecciones', ['local_id' => $nueva]);
    }

    public function test_sin_permisos_no_se_usa_asegurar_acceso(): void
    {
        $personal = $this->personal();
        Sanctum::actingAs($this->userWith(['mis-inspecciones.view']));

        $this->postJson("/api/v1/personal/{$personal->id}/asegurar-acceso", ['correo_empresa' => 'nuevo@example.test'])
            ->assertForbidden();

        $this->assertDatabaseMissing('users', ['email' => 'nuevo@example.test']);
    }

    public function test_quien_arma_inspecciones_no_cambia_el_correo_de_otra_cuenta(): void
    {
        $personal = $this->personal();
        $victima = $this->userWith([], ['personal_id' => $personal->id, 'email' => 'victima@example.test']);
        Sanctum::actingAs($this->userWith(['inspecciones.create']));

        $this->postJson("/api/v1/personal/{$personal->id}/asegurar-acceso", ['correo_empresa' => 'atacante@example.test'])
            ->assertForbidden();

        $this->assertSame('victima@example.test', $victima->fresh()->email);
    }

    public function test_quien_arma_inspecciones_no_reasigna_ni_vincula_cuentas(): void
    {
        $personal = $this->personal();
        $otroPersonal = $this->personal();
        $vinculada = $this->userWith([], ['personal_id' => $otroPersonal->id, 'email' => 'vinculada@example.test']);
        $libre = $this->userWith([], ['email' => 'libre@example.test']);
        Sanctum::actingAs($this->userWith(['inspecciones.create']));

        $this->postJson("/api/v1/personal/{$personal->id}/asegurar-acceso", [
            'correo_empresa' => 'vinculada@example.test',
            'forzar_reasignacion' => true,
        ])->assertForbidden();
        $this->postJson("/api/v1/personal/{$personal->id}/asegurar-acceso", ['correo_empresa' => 'libre@example.test'])
            ->assertForbidden();

        $this->assertSame($otroPersonal->id, $vinculada->fresh()->personal_id);
        $this->assertNull($libre->fresh()->personal_id);
    }

    public function test_quien_arma_inspecciones_da_acceso_a_personal_sin_cuenta(): void
    {
        $personal = $this->personal();
        Sanctum::actingAs($this->userWith(['inspecciones.create']));

        $this->postJson("/api/v1/personal/{$personal->id}/asegurar-acceso", ['correo_empresa' => 'nuevo@example.test'])
            ->assertOk();

        $this->assertDatabaseHas('users', ['email' => 'nuevo@example.test', 'personal_id' => $personal->id]);
    }

    public function test_con_personal_manage_se_gestionan_cuentas_existentes(): void
    {
        $personal = $this->personal();
        $cuenta = $this->userWith([], ['personal_id' => $personal->id, 'email' => 'antes@example.test']);
        Sanctum::actingAs($this->userWith(['personal.manage']));

        $this->postJson("/api/v1/personal/{$personal->id}/asegurar-acceso", ['correo_empresa' => 'despues@example.test'])
            ->assertOk();

        $this->assertSame('despues@example.test', $cuenta->fresh()->email);
    }

    public function test_cors_acepta_la_app_android(): void
    {
        $this->call('OPTIONS', '/api/v1/auth/login', [], [], [], [
            'HTTP_ORIGIN' => 'https://localhost',
            'HTTP_ACCESS_CONTROL_REQUEST_METHOD' => 'POST',
        ])->assertHeader('Access-Control-Allow-Origin', 'https://localhost');
    }

    public function test_el_token_vigente_funciona(): void
    {
        $token = $this->userWith([])->createToken('auth-token')->plainTextToken;
        $this->travel(29)->days();

        $this->withToken($token)->getJson('/api/v1/auth/me')->assertOk();
    }

    public function test_el_token_vence_a_los_30_dias(): void
    {
        $token = $this->userWith([])->createToken('auth-token')->plainTextToken;
        $this->travel(31)->days();

        $this->withToken($token)->getJson('/api/v1/auth/me')->assertUnauthorized();
    }

    public function test_el_login_limita_los_intentos_por_cuenta(): void
    {
        $this->userWith([], ['email' => 'limite@example.test']);
        $this->userWith([], ['email' => 'otra@example.test']);
        $intento = fn (string $email, string $password = 'incorrecta') => $this->postJson(
            '/api/v1/auth/login', ['email' => $email, 'password' => $password]
        );

        foreach (range(1, 5) as $_) {
            $intento('limite@example.test')->assertUnauthorized();
        }

        $intento('limite@example.test', 'secret')
            ->assertStatus(429)
            ->assertJsonPath('success', false);
        $intento('otra@example.test', 'secret')->assertOk();
    }

    public function test_no_existe_el_borrado_libre_de_fotos(): void
    {
        Storage::fake('public');
        Storage::disk('public')->put('inspecciones/ajena.jpg', 'foto');
        Sanctum::actingAs($this->userWith([]));

        $this->deleteJson('/api/v1/upload/foto', ['path' => 'inspecciones/ajena.jpg'])
            ->assertNotFound();

        Storage::disk('public')->assertExists('inspecciones/ajena.jpg');
    }

    private function fotoDe(User $user, string $path = 'inspecciones/fotos_iniciales/a.png'): string
    {
        Storage::fake('fotos');
        Storage::disk('fotos')->put($path, base64_decode(self::PNG));
        ResultadoInspeccion::create([
            'inspeccion_id' => $this->inspeccion($user)->id,
            'registro_fotografico_inicial' => $path,
        ]);

        return '/api/v1/fotos?path=' . urlencode($path);
    }

    public function test_las_fotos_nuevas_no_quedan_en_el_disco_publico(): void
    {
        Storage::fake('public');
        Storage::fake('fotos');

        $path = ImageHelper::saveBase64Image('data:image/png;base64,' . self::PNG, 'inspecciones/fotos_iniciales');

        Storage::disk('fotos')->assertExists($path);
        Storage::disk('public')->assertMissing($path);
    }

    public function test_quien_participa_puede_ver_la_foto(): void
    {
        $user = $this->userWith([]);
        $url = $this->fotoDe($user);
        Sanctum::actingAs($user);

        $this->get($url)->assertOk()->assertHeader('X-Content-Type-Options', 'nosniff');
    }

    public function test_la_foto_exige_sesion(): void
    {
        $url = $this->fotoDe($this->userWith([]));

        $this->getJson($url)->assertUnauthorized();
    }

    public function test_la_foto_de_una_inspeccion_ajena_no_se_entrega(): void
    {
        $url = $this->fotoDe($this->userWith([]));
        Sanctum::actingAs($this->userWith([]));

        $this->getJson($url)->assertNotFound();
    }

    public function test_solo_se_entregan_fotos_registradas(): void
    {
        Storage::fake('fotos');
        Storage::disk('fotos')->put('inspecciones/huerfana.png', base64_decode(self::PNG));
        Sanctum::actingAs($this->userWith([]));

        foreach (['inspecciones/huerfana.png', '../../.env', 'inspecciones/../../.env'] as $path) {
            $this->getJson('/api/v1/fotos?path=' . urlencode($path))->assertNotFound();
        }
    }

    public function test_las_fotos_no_consumen_el_limite_general(): void
    {
        $user = $this->userWith([]);
        $url = $this->fotoDe($user);
        Sanctum::actingAs($user);

        foreach (range(1, 70) as $_) {
            $this->get($url)->assertOk();
        }
    }

    public function test_mover_fotos_al_disco_privado(): void
    {
        Storage::fake('public');
        Storage::fake('fotos');
        Storage::disk('public')->put('inspecciones/fotos_iniciales/a.jpg', 'foto');
        Storage::disk('public')->put('inspecciones/template/plantilla.xlsx', 'x');

        $this->artisan('photos:make-private', ['--dry-run' => true])->assertSuccessful();
        Storage::disk('public')->assertExists('inspecciones/fotos_iniciales/a.jpg');

        $this->artisan('photos:make-private')->assertSuccessful();
        Storage::disk('fotos')->assertExists('inspecciones/fotos_iniciales/a.jpg');
        Storage::disk('public')->assertMissing('inspecciones/fotos_iniciales/a.jpg');
        Storage::disk('public')->assertExists('inspecciones/template/plantilla.xlsx');
    }

    /** Fija la clave inicial sin depender del .env de cada equipo. */
    private function conClaveInicial(?string $valor, callable $accion): void
    {
        $nombre = 'ADMIN_INITIAL_PASSWORD';
        $antes = [$_ENV[$nombre] ?? null, $_SERVER[$nombre] ?? null, getenv($nombre)];
        unset($_ENV[$nombre], $_SERVER[$nombre]);
        putenv($nombre);

        if ($valor !== null) {
            $_ENV[$nombre] = $_SERVER[$nombre] = $valor;
        }

        try {
            $accion();
        } finally {
            unset($_ENV[$nombre], $_SERVER[$nombre]);
            putenv($nombre);

            if ($antes[0] !== null) {
                $_ENV[$nombre] = $antes[0];
            }

            if ($antes[1] !== null) {
                $_SERVER[$nombre] = $antes[1];
            }

            if ($antes[2] !== false) {
                putenv("{$nombre}={$antes[2]}");
            }
        }
    }

    public function test_el_seeder_crea_un_administrador_que_puede_entrar(): void
    {
        Role::create(['name' => 'Administrador']);

        $this->conClaveInicial('clave-de-prueba', fn () => $this->seed(UsersSeeder::class));

        $user = User::where('email', 'john.delacruz@movitecnica.com.pe')->firstOrFail();
        $this->assertTrue(Hash::check('clave-de-prueba', $user->password));
        $this->assertTrue($user->hasRole('Administrador'));
    }

    public function test_el_seeder_exige_la_contrasena_inicial(): void
    {
        $this->expectExceptionMessage('ADMIN_INITIAL_PASSWORD');

        $this->conClaveInicial(null, fn () => (new UsersSeeder())->run());
    }

    public function test_editar_una_inspeccion_entra_en_la_descarga(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        $this->travel(1)->hours();
        $cursor = now();
        $this->travel(1)->minutes();

        $inspeccion->update(['comentario' => 'editada']);

        $this->assertTrue(Inspeccion::modificadasDesde($cursor)->whereKey($inspeccion->id)->exists());
    }

    public function test_cambiar_solo_las_relaciones_entra_en_la_descarga(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        $updatedAt = $inspeccion->fresh()->updated_at;
        $this->travel(1)->hours();
        $cursor = now();
        $this->travel(1)->minutes();

        // Es lo que hace la sincronización al terminar de guardar las relaciones.
        Inspeccion::marcarCambio($inspeccion->id);

        $this->assertTrue(Inspeccion::modificadasDesde($cursor)->whereKey($inspeccion->id)->exists());
        $this->assertEquals($updatedAt, $inspeccion->fresh()->updated_at);
    }

    public function test_cambiar_un_resultado_entra_en_la_descarga_sin_tocar_updated_at(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        $resultado = ResultadoInspeccion::create(['inspeccion_id' => $inspeccion->id]);
        $updatedAt = $inspeccion->fresh()->updated_at;
        $this->travel(1)->hours();
        $cursor = now();
        $this->travel(1)->minutes();

        $resultado->update(['foto_inicial_estado' => 'aprobada']);

        $this->assertTrue(Inspeccion::modificadasDesde($cursor)->whereKey($inspeccion->id)->exists());
        $this->assertEquals($updatedAt, $inspeccion->fresh()->updated_at);
    }

    public function test_eliminar_un_resultado_entra_en_la_descarga(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        $resultado = ResultadoInspeccion::create(['inspeccion_id' => $inspeccion->id]);
        $this->travel(1)->hours();
        $cursor = now();
        $this->travel(1)->minutes();

        $resultado->delete();

        $this->assertTrue(Inspeccion::modificadasDesde($cursor)->whereKey($inspeccion->id)->exists());
    }

    public function test_una_inspeccion_sin_cambios_no_entra_en_la_descarga(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        $this->travel(1)->hours();

        $this->assertFalse(Inspeccion::modificadasDesde(now())->whereKey($inspeccion->id)->exists());
    }

    public function test_un_borrado_llega_a_quien_no_creo_la_inspeccion(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        $inspeccion->delete();
        Sanctum::actingAs($this->userWith([]));

        $this->getJson('/api/v1/sync/inspecciones/deleted')
            ->assertOk()
            ->assertJsonPath('data.0.local_id', $inspeccion->local_id)
            ->assertJsonMissingPath('data.0.numero_registro');
    }

    public function test_solo_se_devuelven_los_catalogos_cambiados(): void
    {
        $filtrar = new ReflectionMethod(SyncController::class, 'filtrarCatalogosCambiados');
        $filtrar->setAccessible(true);
        $controller = app(SyncController::class);
        $catalogos = ['areas' => collect([['id' => 1]]), 'cargos' => collect([['id' => 2]])];

        [$primera, $versiones] = $filtrar->invoke($controller, $catalogos, []);
        $this->assertSame(['areas', 'cargos'], array_keys($primera));

        [$sinCambios] = $filtrar->invoke($controller, $catalogos, $versiones);
        $this->assertSame([], $sinCambios);

        $catalogos['cargos'] = collect();
        [$conBaja, $nuevas] = $filtrar->invoke($controller, $catalogos, $versiones);
        $this->assertSame(['cargos'], array_keys($conBaja));
        $this->assertNotSame($versiones['cargos'], $nuevas['cargos']);
    }

    private function enviarInspeccion(Inspeccion $inspeccion, array $extra): array
    {
        return $this->postJson('/api/v1/sync/inspecciones', [
            'inspecciones' => [array_merge($this->syncPayload($inspeccion->local_id)['inspecciones'][0], $extra)],
        ])->assertOk()->json('data');
    }

    public function test_el_reloj_atrasado_no_provoca_un_conflicto_falso(): void
    {
        $user = $this->userWith(['inspecciones.update']);
        $inspeccion = $this->inspeccion($user);
        Sanctum::actingAs($user);

        $data = $this->enviarInspeccion($inspeccion, [
            'version' => $inspeccion->fresh()->version,
            'updated_at' => now()->subYear()->toISOString(),
        ]);

        $this->assertSame([], $data['errores']);
        $this->assertSame($inspeccion->fresh()->version, $data['sincronizados'][0]['version']);
    }

    public function test_el_reloj_adelantado_no_sobrescribe_el_trabajo_de_otro(): void
    {
        $user = $this->userWith(['inspecciones.update']);
        $inspeccion = $this->inspeccion($user);
        $versionVieja = $inspeccion->fresh()->version;
        $inspeccion->update(['comentario' => 'de otra persona']);
        Sanctum::actingAs($user);

        $data = $this->enviarInspeccion($inspeccion, [
            'version' => $versionVieja,
            'updated_at' => now()->addYear()->toISOString(),
            'comentario' => 'mia',
        ]);

        $this->assertTrue($data['errores'][0]['conflict']);
        $this->assertSame($inspeccion->fresh()->version, $data['errores'][0]['server_version']);
        $this->assertSame('de otra persona', $inspeccion->fresh()->comentario);
    }

    public function test_aprobar_una_foto_genera_conflicto_con_una_copia_vieja(): void
    {
        $user = $this->userWith(['inspecciones.update']);
        $inspeccion = $this->inspeccion($user);
        $resultado = ResultadoInspeccion::create(['inspeccion_id' => $inspeccion->id]);
        $versionVieja = $inspeccion->fresh()->version;
        $resultado->update(['foto_inicial_estado' => 'aprobada']);
        Sanctum::actingAs($user);

        $data = $this->enviarInspeccion($inspeccion, ['version' => $versionVieja]);

        $this->assertTrue($data['errores'][0]['conflict']);
    }

    public function test_las_copias_sin_version_siguen_comparando_fechas(): void
    {
        $user = $this->userWith(['inspecciones.update']);
        $inspeccion = $this->inspeccion($user);
        Sanctum::actingAs($user);

        $data = $this->enviarInspeccion($inspeccion, ['updated_at' => now()->subYear()->toISOString()]);

        $this->assertTrue($data['errores'][0]['conflict']);
    }

    public function test_crear_y_editar_por_api_exige_permiso(): void
    {
        $user = $this->userWith([]);
        $inspeccion = $this->inspeccion($user);
        Sanctum::actingAs($user);

        $this->postJson('/api/v1/inspecciones', [])->assertForbidden();
        $this->putJson("/api/v1/inspecciones/{$inspeccion->id}", [])->assertForbidden();
        $this->deleteJson("/api/v1/inspecciones/{$inspeccion->id}")->assertForbidden();
    }

    public function test_la_plantilla_guarda_todo_como_texto_y_el_domicilio_visible(): void
    {
        $user = $this->userWith([]);
        $inspeccion = $this->inspeccion($user, [
            'objetivo' => '=HYPERLINK("http://atacante.test","clic")',
            'domicilio' => 'Av. Real 123',
            'actividad_economica' => 'Minería',
        ]);
        $this->esquemaDePlantilla();
        Sanctum::actingAs($user);

        $response = $this->get("/api/v1/inspecciones/{$inspeccion->local_id}/template")->assertOk();
        $hoja = \PhpOffice\PhpSpreadsheet\IOFactory::load($response->baseResponse->getFile()->getPathname())->getActiveSheet();

        $this->assertSame(\PhpOffice\PhpSpreadsheet\Cell\DataType::TYPE_STRING, $hoja->getCell('A19')->getDataType());
        $this->assertSame('=HYPERLINK("http://atacante.test","clic")', $hoja->getCell('A19')->getValue());
        $this->assertSame('Av. Real 123', $hoja->getCell('F12')->getValue());
        $this->assertSame('Minería', $hoja->getCell('I12')->getValue());
    }

    /** Tablas que la plantilla consulta y que el esquema mínimo no trae. */
    private function esquemaDePlantilla(): void
    {
        Schema::table('personal', fn (Blueprint $table) => $table->foreignId('cargo_id')->nullable());
        Schema::create('cargos', function (Blueprint $table) {
            $table->id();
            $table->string('name')->nullable();
            $table->timestamps();
            $table->softDeletes();
        });
        Schema::create('areas', function (Blueprint $table) {
            $table->id();
            $table->string('name');
            $table->timestamps();
            $table->softDeletes();
        });
        foreach (['inspeccion_areas', 'inspeccion_inspectores', 'inspeccion_responsables_area', 'responsable_registro'] as $nombre) {
            Schema::create($nombre, function (Blueprint $table) {
                $table->id();
                $table->string('local_id')->nullable();
                $table->foreignId('inspeccion_id');
                $table->foreignId('area_id')->nullable();
                $table->foreignId('personal_id')->nullable();
                $table->date('fecha_firma')->nullable();
                $table->text('firma_digital')->nullable();
                $table->timestamps();
                $table->softDeletes();
            });
        }
    }

    public function test_la_plantilla_no_se_descarga_de_una_inspeccion_ajena(): void
    {
        $inspeccion = $this->inspeccion($this->userWith([]));
        Sanctum::actingAs($this->userWith([]));

        $this->getJson("/api/v1/inspecciones/{$inspeccion->local_id}/template")->assertNotFound();
    }

    public function test_visible_para_sigue_el_criterio_de_la_descarga(): void
    {
        $propia = $this->userWith([]);
        $otra = $this->userWith([]);
        $operador = $this->userWith([]);
        $operador->roles()->attach(Role::create(['name' => 'Operador'])->id);
        $inspeccion = $this->inspeccion($propia);

        $this->assertTrue(Inspeccion::visiblePara($propia)->whereKey($inspeccion->id)->exists());
        $this->assertFalse(Inspeccion::visiblePara($otra)->whereKey($inspeccion->id)->exists());
        $this->assertTrue(Inspeccion::visiblePara($operador)->whereKey($inspeccion->id)->exists());
    }

    public function test_el_historial_de_fotos_respeta_el_acceso(): void
    {
        $duena = $this->userWith([]);
        $resultado = ResultadoInspeccion::create(['inspeccion_id' => $this->inspeccion($duena)->id]);

        Sanctum::actingAs($this->userWith([]));
        $this->getJson("/api/v1/resultados/{$resultado->id}/aprobaciones")->assertForbidden();

        Sanctum::actingAs($duena);
        $this->getJson("/api/v1/resultados/{$resultado->id}/aprobaciones")->assertOk();
    }

    public function test_listar_usuarios_exige_permiso(): void
    {
        Sanctum::actingAs($this->userWith([]));
        $this->getJson('/api/v1/usuarios')->assertForbidden();

        Sanctum::actingAs($this->userWith(['usuarios.view']));
        $this->getJson('/api/v1/usuarios')->assertOk();
    }

    public function test_quien_gestiona_usuarios_puede_listar_roles(): void
    {
        Sanctum::actingAs($this->userWith([]));
        $this->getJson('/api/v1/roles')->assertForbidden();
        $this->getJson('/api/v1/permisos')->assertForbidden();

        Sanctum::actingAs($this->userWith(['users.manage']));
        $this->getJson('/api/v1/roles')->assertOk();
    }

    public function test_los_inspectores_de_una_inspeccion_no_incluyen_el_dni(): void
    {
        $columnas = (new Inspeccion())->inspectores()->getQuery()->getQuery()->columns;

        $this->assertContains('personal.id', $columnas);
        $this->assertNotContains('personal.dni', $columnas);
    }

    public function test_sincronizar_personal_exige_permiso(): void
    {
        Sanctum::actingAs($this->userWith(['personal.view']));

        $this->postJson('/api/v1/personal/sync-from-api')->assertForbidden();
    }

    public function test_sin_debug_no_se_expone_el_detalle_del_error(): void
    {
        config(['app.debug' => false]);
        Schema::drop('users');

        $respuesta = $this->postJson('/api/v1/auth/login', ['email' => 'a@example.test', 'password' => 'x'])
            ->assertStatus(500)
            ->assertJsonPath('error', null);

        $this->assertStringNotContainsString('users', $respuesta->getContent());
    }
}

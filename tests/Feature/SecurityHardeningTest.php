<?php

namespace Tests\Feature;

use App\Helpers\ImageHelper;
use App\Http\Controllers\Api\InspeccionController;
use App\Models\Inspeccion;
use App\Models\Permission;
use App\Models\Personal;
use App\Models\Role;
use App\Models\User;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Http\UploadedFile;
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
        Storage::fake('public');

        $path = ImageHelper::saveBase64Image('data:image/php;base64,' . self::PNG, 'inspecciones', 'x');

        $this->assertStringEndsWith('.png', $path);
    }

    public function test_rechaza_contenido_que_no_es_imagen(): void
    {
        Storage::fake('public');

        $php = base64_encode('<?php echo "x"; ?>');

        $this->assertNull(ImageHelper::saveBase64Image("data:image/php;base64,{$php}", 'inspecciones'));
        $this->assertNull(ImageHelper::saveBase64Image("data:image/png;base64,{$php}", 'inspecciones'));
        $this->assertNull(ImageHelper::saveBase64Image('data:image/png;base64,%%%', 'inspecciones'));
        $this->assertSame([], Storage::disk('public')->allFiles());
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
        Storage::fake('public');
        Storage::disk('public')->put('inspecciones/foto.jpg', 'x');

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
            ->assertStatus(405);

        Storage::disk('public')->assertExists('inspecciones/ajena.jpg');
    }

    public function test_la_subida_usa_la_extension_del_contenido(): void
    {
        Storage::fake('public');
        Sanctum::actingAs($this->userWith([]));
        $ruta = tempnam(sys_get_temp_dir(), 'foto');
        file_put_contents($ruta, base64_decode(self::PNG));
        $archivo = new UploadedFile($ruta, 'foto.jpg', null, null, true);

        $path = $this->post('/api/v1/upload/foto', ['foto' => $archivo, 'tipo' => 'inicial'], ['Accept' => 'application/json'])
            ->assertOk()
            ->json('data.path');

        $this->assertStringEndsWith('.png', $path);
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

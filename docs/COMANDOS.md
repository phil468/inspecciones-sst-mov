# Comandos

## Desarrollo

```bash
php artisan serve                       # API en el puerto 8000
php artisan queue:work                  # Envío de correos en segundo plano
cd frontend && npx ng serve --port 8100 # App web
```

## Comandos del proyecto

### Usuarios

```bash
php artisan user:manage list
php artisan user:manage activate --email=persona@example.com
php artisan user:manage deactivate --id=5
php artisan user:manage assign-role --email=persona@example.com --role=Supervisor
php artisan user:manage remove-role --id=5 --role=Operador
```

### Personal

```bash
php artisan personal:sync-from-api      # Actualiza desde la API externa
php artisan personal:update-names       # Actualiza nombres del personal
```

### Inspecciones

```bash
# Revisa primero qué se limpiaría
php artisan inspecciones:clean-duplicates --dry-run

# Limpia duplicados en áreas e inspectores
php artisan inspecciones:clean-duplicates

# Solo una inspección, por ID
php artisan inspecciones:clean-duplicates --inspeccion=123

# Elimina también las relaciones marcadas como borradas
php artisan inspecciones:clean-duplicates --purge-trashed
```

### Fotos

```bash
# Convierte fotos guardadas en base64 a archivos
php artisan photos:migrate-base64 --dry-run
php artisan photos:migrate-base64 --limit=100

# Mueve las fotos del disco público antiguo al disco privado
php artisan photos:make-private --dry-run
php artisan photos:make-private
```

Usa `--dry-run` antes de ejecutar estos comandos en producción.

## Base de datos

```bash
php artisan migrate
php artisan migrate:status
php artisan db:seed
php artisan db:seed --class=PersonalDemoSeeder
```

`migrate:fresh` borra todas las tablas. No lo uses en producción.

## Caché

```bash
php artisan optimize:clear              # Limpia toda la caché
php artisan config:cache                # Producción
php artisan route:cache                 # Producción
```

## Consulta

```bash
php artisan route:list --path=api       # Rutas de la API
php artisan schedule:list               # Tareas programadas
php artisan tinker                      # Consola interactiva
```

## Pruebas

```bash
php vendor/bin/phpunit
node --test tests/*.cjs
cd frontend && npx tsc --noEmit -p tsconfig.app.json
```

## Frontend y Android

```bash
cd frontend
npm run build
npx cap sync android
npx cap open android
```

## Tareas programadas

Requieren el cron de Laravel en el servidor:

```cron
* * * * * cd /var/www/inspeccionessst && php artisan schedule:run >> /dev/null 2>&1
```

| Tarea | Frecuencia |
|---|---|
| `sanctum:prune-expired --hours=24` | Diaria |
| `personal:sync-from-api` | Diaria, a la hora de `hora_actualizacion_personal` |

## Logs

```bash
tail -f storage/logs/laravel.log
tail -f storage/logs/personal-actualizacion.log
```

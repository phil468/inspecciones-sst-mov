# Instalación local

Esta guía deja el proyecto funcionando en un equipo de desarrollo. Para un servidor, usa la [guía de despliegue](DEPLOYMENT_GUIDE.md).

## Requisitos

- PHP 8.1 o superior, con las extensiones `fileinfo`, `gd`, `mbstring`, `pdo_mysql` y `zip`
- Composer
- MySQL o MariaDB
- Node.js 20.19 o superior
- Android Studio y su SDK, solo para compilar la app Android

## 1. Instalar dependencias

```bash
composer install
cd frontend
npm install
cd ..
```

## 2. Crear la base de datos

```sql
CREATE DATABASE inspeccionessst CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
```

## 3. Configurar el entorno

```bash
cp .env.example .env
php artisan key:generate
```

Revisa estos valores en `.env`:

```env
APP_NAME="Inspecciones SST"
APP_URL=http://localhost:8000
FRONTEND_URL=http://localhost:8100

DB_CONNECTION=mysql
DB_HOST=127.0.0.1
DB_PORT=3306
DB_DATABASE=inspeccionessst
DB_USERNAME=root
DB_PASSWORD=

MICROSOFT_CLIENT_ID=
MICROSOFT_CLIENT_SECRET=
MICROSOFT_REDIRECT_URI=http://localhost:8000/api/v1/auth/microsoft/callback

# Sandbox de correo para desarrollo
MAIL_MAILER=smtp
MAIL_HOST=sandbox.smtp.mailtrap.io
MAIL_PORT=2525
MAIL_USERNAME=
MAIL_PASSWORD=

SANCTUM_EXPIRATION=43200
```

El archivo `.env` no se versiona. No subas credenciales al repositorio.

## 4. Crear las tablas y los datos iniciales

```bash
php artisan migrate --seed
```

Los seeders crean roles, permisos, catálogos y un usuario inicial. Revisa `database/seeders/UsersSeeder.php` antes de ejecutarlos en un entorno compartido.

Para cargar personal ficticio de prueba:

```bash
php artisan db:seed --class=PersonalDemoSeeder
```

## 5. Crear el enlace de storage

Sin este enlace las fotos se guardan, pero no se ven: `/storage/...` responde 404.

```bash
php artisan storage:link
```

Crea `public/storage` apuntando a `storage/app/public`. Git no lo guarda, así que hay que ejecutarlo en cada instalación nueva.

## 6. Ajustar el límite de subida

Las inspecciones viajan con sus fotos. En `php.ini`, usa al menos:

```ini
post_max_size = 32M
upload_max_filesize = 32M
```

Reinicia la API después de cambiarlo.

## 7. Levantar la aplicación

Usa una terminal para cada proceso:

```bash
php artisan serve                  # API en http://localhost:8000
php artisan queue:work             # Envío de correos en segundo plano
cd frontend && npx ng serve --port 8100
```

Abre `http://localhost:8100`. La URL de la API se define en `frontend/src/environments/environment.ts`.

Si usas otro puerto u origen para el frontend, agrégalo en `allowed_origins` de `config/cors.php`.

## 8. Compilar Android

```bash
cd frontend
npm run build
npx cap sync android
npx cap open android
```

El identificador de la app es `pe.movitecnica.inspeccionessst`. El origen de la app dentro del celular es `https://localhost`, ya permitido en `config/cors.php`.

## Problemas frecuentes

| Síntoma | Causa probable |
|---|---|
| Las fotos dan 404 | Falta `php artisan storage:link` |
| El navegador bloquea las llamadas por CORS | El origen no está en `config/cors.php` |
| Error 413 al sincronizar | Límite de subida bajo en PHP o Nginx |
| No llegan los correos | `queue:work` no está corriendo o faltan datos de `MAIL_*` |
| 429 al iniciar sesión | Se superaron 5 intentos por minuto; espera un minuto |

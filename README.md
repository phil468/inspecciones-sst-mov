# Inspecciones SST

Aplicación de Movitécnica para registrar inspecciones de seguridad y salud en el trabajo y dar seguimiento a sus hallazgos. Funciona sin conexión: guarda primero en el dispositivo y sincroniza con el servidor cuando hay red.

## Funciones principales

- Inspecciones con resultados, nivel de riesgo y fotos iniciales y finales.
- Seguimiento por responsables, con aprobación de fotos por los inspectores.
- Trabajo sin conexión y sincronización automática y manual.
- Reducción de fotos en el dispositivo antes de enviarlas.
- Fotos privadas: solo las ve quien tiene acceso a la inspección.
- Notificaciones por correo.
- Acceso por roles y permisos, con login por correo o cuenta de Microsoft.
- Mantenimiento de empresas, sedes, áreas, cargos, campañas y personal.
- Web y Android.

## Stack

| Parte | Tecnología |
|---|---|
| Backend | PHP 8.1+, Laravel 10, Sanctum, Socialite (Microsoft), PhpSpreadsheet |
| Base de datos | MySQL o MariaDB |
| Frontend | Angular 20, Ionic 8, Capacitor 7 |
| Datos locales | IndexedDB con Dexie 4 |

El backend se migrará a C#. Hasta entonces, esta documentación describe la versión en Laravel.

## Inicio rápido

```bash
# Backend
composer install
cp .env.example .env
php artisan key:generate
php artisan migrate --seed
php artisan serve

# Frontend, en otra terminal
cd frontend
npm install
npx ng serve --port 8100
```

La API queda en `http://localhost:8000/api/v1` y la app en `http://localhost:8100`. La guía completa está en [docs/INSTALACION.md](docs/INSTALACION.md).

## Documentación

| Documento | Contenido |
|---|---|
| [Manual de usuario](docs/MANUAL_USUARIO.md) | Cómo usar el sistema |
| [Documento técnico](docs/DOCUMENTO_TECNICO.md) | Cómo está construido y por qué |
| [Instalación](docs/INSTALACION.md) | Entorno local paso a paso |
| [Despliegue](docs/DEPLOYMENT_GUIDE.md) | Servidor de producción y lista final |
| [Comandos](docs/COMANDOS.md) | Comandos del proyecto y de uso frecuente |
| [Administración](docs/ADMIN_GUIDE.md) | Usuarios, roles y acceso de personal |
| [Permisos](docs/PERMISOS.md) | Permisos, roles y cómo agregar nuevos |
| [Autenticación](docs/AUTH_API.md) | Login, tokens y sesiones |
| [API](docs/BACKEND_API.md) | Todas las rutas y sus permisos |
| [API de usuarios y roles](docs/API_USUARIOS_ROLES.md) | Ejemplos de esos endpoints |
| [Funcionamiento sin conexión](docs/OFFLINE_FIRST.md) | Datos locales y sincronización |
| [Notificaciones push](docs/PUSH_NOTIFICATIONS.md) | Estado actual y configuración |
| [Análisis del proyecto](docs/ANALISIS_PROYECTO_ESTRUCTURA.md) | Estructura y flujo técnico |
| [Cronograma de mejoras](docs/CRONOGRAMA_MEJORAS.md) | Plan de mejoras propuesto |

## Estructura

```text
app/            Backend: controladores, modelos, servicios y comandos
config/         Configuración de Laravel
database/       Migraciones y seeders
routes/api.php  Rutas de la API (v1)
tests/          Pruebas de PHPUnit y Node
frontend/       App Ionic/Angular y proyecto Android
docs/           Documentación
```

## Pruebas

```bash
php vendor/bin/phpunit          # Backend, con SQLite en memoria
node --test tests/*.cjs         # Sincronización, sesión y caché de empresas
```

Requieren `composer install` y `npm install` en `frontend/`. Las pruebas de PHPUnit no tocan la base de datos local.

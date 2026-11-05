# Administración

Esta guía explica cómo gestionar usuarios, roles y el acceso del personal. Requiere los permisos `users.manage`, `roles.manage` o `personal.manage`, según la tarea.

## Usuarios y personal

Son dos conceptos distintos:

- **Personal:** una persona de la empresa. Puede ser inspector o responsable, aunque no use la app.
- **Usuario:** una cuenta que inicia sesión. Se vincula al personal con `personal_id`.

El vínculo es importante: Mis Inspecciones y las notificaciones se basan en él. Un usuario sin personal vinculado no verá inspecciones donde participa.

## Dar acceso a una persona

**Con Microsoft:** la persona inicia sesión con su cuenta corporativa. El sistema crea el usuario con el rol `Personal`.

**Desde una inspección:** quien tenga `inspecciones.create` o `inspecciones.update` puede dar acceso a personal que aún no tiene cuenta.

Cambiar el correo de una cuenta existente, vincular una cuenta o reasignarla a otra persona requiere `personal.manage`.

## Roles

Los roles se gestionan desde Mantenimiento o con la API. Los roles iniciales y sus permisos están en [PERMISOS.md](PERMISOS.md).

Después de cambiar el rol de alguien, esa persona debe volver a iniciar sesión para ver los cambios.

## Desde la línea de comandos

```bash
php artisan user:manage list
php artisan user:manage activate --email=persona@example.com
php artisan user:manage deactivate --id=5
php artisan user:manage assign-role --email=persona@example.com --role=Supervisor
php artisan user:manage remove-role --id=5 --role=Operador
```

## Desactivar una cuenta

Un usuario inactivo no puede iniciar sesión. Para cortar el acceso al momento, revoca también sus tokens, porque los ya emitidos siguen hasta que vencen.

Cuando alguien deja la empresa, márcalo como cesado en Personal y desactiva su usuario.

## Sesiones

Las sesiones vencen a los 30 días. Si alguien pierde un dispositivo, revoca sus tokens:

```bash
php artisan tinker
>>> App\Models\User::where('email', 'persona@example.com')->first()->tokens()->delete();
```

## Personal externo

El personal se puede actualizar desde la API externa con `php artisan personal:sync-from-api`. La tarea también corre una vez al día, a la hora de `config('app.hora_actualizacion_personal')`, si el cron de Laravel está activo.

## Referencias

- [Permisos](PERMISOS.md)
- [API de usuarios y roles](API_USUARIOS_ROLES.md)
- [Autenticación](AUTH_API.md)

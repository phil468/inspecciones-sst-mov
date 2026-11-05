# Permisos

El acceso se controla con roles y permisos. Un usuario tiene uno o más roles, y cada rol agrupa permisos. Los datos están en las tablas `roles`, `permissions`, `user_role` y `role_permission`.

## Permisos en uso

| Permiso | Permite |
|---|---|
| `inspecciones.view` | Ver inspecciones |
| `inspecciones.create` | Crear inspecciones, también al sincronizar |
| `inspecciones.update` | Editar inspecciones, también al sincronizar |
| `inspecciones.delete` | Eliminar inspecciones |
| `inspecciones.manage` | Gestionar inspecciones |
| `mis-inspecciones.view` | Ver Mis Inspecciones |
| `personal.view` / `personal.manage` | Ver o gestionar personal y sus cuentas |
| `personal.sync` | Sincronizar personal desde la API externa |
| `empresas.view` / `empresas.manage` | Ver o gestionar empresas |
| `fundos.manage` | Gestionar sedes |
| `areas.view` / `areas.manage` | Ver o gestionar áreas |
| `cargos.view` / `cargos.manage` | Ver o gestionar cargos |
| `campanias.manage` | Gestionar campañas |
| `usuarios.view` / `users.manage` | Ver o gestionar usuarios |
| `roles.view` / `roles.manage` | Ver o gestionar roles |
| `sync.execute` | Ejecutar la sincronización |

En la interfaz, los *fundos* se llaman **sedes**. El código, las tablas y los permisos conservan el nombre `fundos`.

La tabla resume los permisos principales. La lista exacta de cada ruta está en [BACKEND_API.md](BACKEND_API.md).

## Roles iniciales

| Rol | Uso |
|---|---|
| Administrador | Todos los permisos |
| Supervisor | Inspecciones, catálogos y consulta de personal, empresas, áreas y cargos |
| Operador | Crear y editar inspecciones, y sincronizar |
| Personal | Ver Mis Inspecciones. Es el rol de los usuarios nuevos |

Los seeders son `RolesAndPermissionsSeeder`, `PermissionsSeeder` y `PersonalRoleSeeder`.

## Permisos heredados

`app/Constants/Permissions.php` y los seeders aún incluyen permisos del sistema anterior, como `registros.*`, `materiales.*`, `lotes.*` y `motivos.*`. Esas pantallas no forman parte del flujo de inspecciones.

## Uso en el backend

En rutas, con el middleware `permission`:

```php
Route::middleware('permission:fundos.manage')->group(function () {
    Route::post('/fundos', [FundoController::class, 'store']);
});
```

Si una ruta acepta varios permisos, se separan por coma y basta con tener uno:

```php
Route::middleware('permission:usuarios.view,users.manage')->group(function () {
    Route::get('/usuarios', [UserController::class, 'index']);
});
```

En controladores:

```php
if (!$request->user()->hasPermission('inspecciones.delete')) {
    abort(403);
}
```

`SyncController` y `PersonalController` validan permisos dentro de cada acción, así que no todas las restricciones aparecen en `routes/api.php`.

Para consultar inspecciones se usa el scope `Inspeccion::visiblePara($user)`. Administrador, Supervisor y Operador ven todas; los demás, solo aquellas en las que participan.

## Uso en el frontend

```typescript
if (this.authService.hasPermission('inspecciones.create')) {
  // Mostrar la acción
}
```

Las rutas se protegen con `AuthGuard` y `PermissionGuard`. El menú oculta las secciones sin opciones disponibles.

Estas comprobaciones solo mejoran la experiencia. La seguridad real está en el backend.

## Agregar un permiso

1. Agrega la constante y su descripción en `app/Constants/Permissions.php`.
2. Agrégalo a los roles en el seeder correspondiente.
3. Ejecuta `php artisan db:seed --class=PermissionsSeeder`.
4. Protege la ruta o la acción en el backend.
5. Ajusta el menú y las pantallas en el frontend.
6. Vuelve a iniciar sesión, porque el frontend guarda los permisos del usuario.

## Pendiente conocido

El rol Supervisor mezcla permisos como `fundos.create` y `fundos.update`, mientras que la API exige `fundos.manage`. Un Supervisor podría ver acciones que luego terminan en 403. Se resolverá al migrar el backend a C#, con un único modelo de permisos.

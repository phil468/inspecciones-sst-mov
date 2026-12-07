using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Services;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

public record RegistroSimple(long Id, string? LocalId, long UserId, long CampaniaId, long FundoId,
    [property: JsonConverter(typeof(DecimalTextoConverter))] decimal Cantidad,
    string? NumeroTractor, string? Observaciones, DateTime FechaRegistro, bool Synced, DateTime? SyncedAt,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt);

public record PermisoSimple(long Id, string Name, string? Description, string Resource, string Action);

public record RolConPermisos(long Id, string Name, string? Description, List<PermisoSimple> Permissions,
    DateTime? CreatedAt, DateTime? UpdatedAt);

public record RolDetalle(long Id, string Name, string? Description, List<PermisoSimple> Permissions, int UsersCount,
    DateTime? CreatedAt, DateTime? UpdatedAt);

/// <summary>Rol recién guardado: como $role->load('permissions') de Laravel (permisos con pivot).</summary>
public record RolGuardado(long Id, string Name, string? Description, DateTime? CreatedAt, DateTime? UpdatedAt,
    List<PermissionDto> Permissions);

/// <summary>Reglas comunes de usuarios y roles: nadie puede dar ni tocar más permisos de los que tiene.</summary>
public static class Privilegios
{
    /// <summary>Roles que el código busca por nombre: no se pueden borrar ni renombrar.</summary>
    public static readonly HashSet<string> RolesDelSistema = ["Administrador", "Supervisor", "Operador", "Personal"];

    public const string RolAdministrador = "Administrador";

    public static HashSet<string> DelActor(ClaimsPrincipal user) =>
        user.FindAll(TokenAuthenticationHandler.ClaimPermiso).Select(c => c.Value).ToHashSet();

    /// <summary>Permisos que dan los roles indicados.</summary>
    public static async Task<HashSet<string>> DeRolesAsync(AppDbContext db, IEnumerable<long> roleIds, CancellationToken ct)
    {
        var ids = roleIds.ToList();
        return (await db.RolePermissions.Where(rp => ids.Contains(rp.RoleId)).Select(rp => rp.Permission!.Name)
            .Distinct().ToListAsync(ct)).ToHashSet();
    }

    public static async Task<HashSet<string>> DeUsuarioAsync(AppDbContext db, long userId, CancellationToken ct) =>
        (await db.UserRoles.Where(ur => ur.UserId == userId)
            .SelectMany(ur => ur.Role!.RolePermissions.Select(rp => rp.Permission!.Name))
            .Distinct().ToListAsync(ct)).ToHashSet();

    /// <summary>Hash bcrypt con el prefijo $2y$ de PHP, para que Laravel también lo acepte.</summary>
    public static string HashClave(string clave) =>
        BCrypt.Net.BCrypt.HashPassword(clave, BCrypt.Net.BCrypt.GenerateSalt(12, 'y'));
}

/// <summary>
/// Usuarios del sistema (pantalla Usuarios). Mismas rutas y JSON que UserController de Laravel.
/// Ver y listar pide users.view; crear, editar y borrar, users.create, users.update y users.delete.
///
/// Corregido respecto a Laravel:
/// - Nadie puede asignar un rol con permisos que él no tiene, ni modificar o borrar a un usuario
///   con más permisos que los suyos (antes users.manage permitía tomar cualquier cuenta).
/// - Nadie puede desactivarse ni cambiarse los roles a sí mismo (evita quedarse sin administrador).
/// - Cambiar la contraseña o desactivar a un usuario cierra sus sesiones abiertas.
/// - Un usuario con inspecciones o registros no se borra (antes daba error 500): se desactiva.
/// - Quitar un rol lee el id de la ruta (antes lo pedía en el cuerpo y siempre fallaba).
/// - Las contraseñas no pueden superar 72 bytes, el límite de bcrypt.
/// </summary>
public class UsuariosController(AppDbContext db, IAvisosEnVivo avisos) : CatalogoControllerBase(db)
{
    [HttpGet("usuarios")]
    [RequierePermiso("users.view")]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        var q = Db.Users.AsNoTracking().Include(u => u.UserRoles).ThenInclude(ur => ur.Role).Include(u => u.Personal).AsQueryable();
        if (Request.Query.ContainsKey("activo"))
        {
            var activo = Consulta("activo", false);
            q = q.Where(u => u.Activo == activo);
        }
        var buscar = Request.Query["buscar"].ToString().Trim();
        if (buscar.Length > 0) q = q.Where(u => u.Name.Contains(buscar) || u.Email.Contains(buscar) || (u.Personal != null && u.Personal.Dni!.Contains(buscar)));

        var data = await q.OrderBy(u => u.Name).ThenBy(u => u.Id).AsSplitQuery().ToListAsync(ct);
        return Ok(new { success = true, data = data.Select(u => UsuarioCuenta.De(u, conRoles: true)) });
    }

    [HttpGet("usuarios/{id:long}")]
    [RequierePermiso("users.view")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var usuario = await CargarAsync(id, ct);
        if (usuario is null) return NoEncontrado("Usuario no encontrado");
        var registros = await Db.Registros.AsNoTracking().Where(r => r.UserId == id).OrderBy(r => r.Id)
            .Select(r => new RegistroSimple(r.Id, r.LocalId, r.UserId, r.CampaniaId, r.FundoId, r.Cantidad,
                r.NumeroTractor, r.Observaciones, r.FechaRegistro, r.Synced, r.SyncedAt, r.CreatedAt,
                r.UpdatedAt, r.DeletedAt))
            .ToListAsync(ct);
        var dto = UsuarioDto.Desde(usuario, incluirPersonal: false);
        var personal = usuario.PersonalId is { } pid
            ? await Db.Personal.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == pid)
                .Select(p => new { id = p.Id, name = p.Name, dni = p.Dni, correo_empresa = p.CorreoEmpresa, cesado = p.Cesado == 1 }).FirstOrDefaultAsync(ct)
            : null;
        return Ok(new
        {
            success = true,
            data = new Dictionary<string, object?>(Campos(dto))
            {
                ["registros"] = registros, ["personal"] = personal, ["debe_cambiar_clave"] = usuario.DebeCambiarClave,
                ["email_anterior"] = usuario.EmailAnterior,
            },
        });
    }

    [HttpPost("usuarios")]
    [RequierePermiso("users.create")]
    public Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(null, cuerpo, ct);

    [HttpPut("usuarios/{id:long}")]
    [RequierePermiso("users.update")]
    public Task<IActionResult> Editar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(id, cuerpo, ct);

    private async Task<IActionResult> Guardar(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var servicios = HttpContext.RequestServices;
        var dominio = servicios.GetRequiredService<Microsoft.Extensions.Options.IOptions<Services.Directorio.OpcionesDirectorio>>().Value.DominioCorporativo;
        var nuevo = id is null;
        var usuario = nuevo ? new User { Activo = true } : await Db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (usuario is null) return NoEncontrado("Usuario no encontrado");
        var actorId = User.UserId();
        var propio = usuario.Id == actorId;
        if (!nuevo && await SuperaAlActorAsync(usuario.Id, ct)) return Prohibido("No puedes modificar a un usuario con más permisos que los tuyos");

        var (e, errores) = Leer(cuerpo);
        string? name = null, email = null, clave = null;
        if (nuevo || e.Tiene("name")) name = e.Texto("name", requerido: !e.Tiene("personal_id"), max: 255)?.Trim();
        if (nuevo || e.Tiene("email"))
        {
            email = e.Texto("email", requerido: true, max: 255)?.Trim().ToLowerInvariant();
            if (email is not null && !new EmailAddressAttribute().IsValid(email)) e.Error("email", "El campo email debe ser un correo válido.");
            else if (email is not null && await Db.Users.AnyAsync(u => u.Email == email && u.Id != usuario.Id, ct))
                e.Error("email", "El email ya está registrado.");
            else if (email is not null && CuentasUsuario.ValidarDominio(email, User, dominio) is { } errorDominio)
                e.Error("email", errorDominio);
            // El correo es la identidad del usuario: solo un administrador lo cambia.
            if (!nuevo && email is not null && !string.Equals(email, usuario.Email, StringComparison.OrdinalIgnoreCase)
                && !Inspecciones.EsAdministrador(User))
                e.Error("email", "Solo un administrador puede cambiar el correo de un usuario.");
        }

        // personal_id: la ficha del trabajador. El nombre del usuario pasa a ser el de la ficha.
        var cambiaPersonal = e.Tiene("personal_id");
        var personalId = cambiaPersonal ? e.Entero("personal_id") : null;
        Personal? fichaNueva = null;
        if (personalId is { } fid)
        {
            fichaNueva = await Db.Personal.FirstOrDefaultAsync(p => p.Id == fid, ct);
            if (fichaNueva is null) e.Error("personal_id", "El personal seleccionado no existe.");
            else if (fichaNueva.Cesado == 1) e.Error("personal_id", "El personal seleccionado está cesado.");
            else if (await Db.Users.AnyAsync(u => u.PersonalId == fid && u.Activo && u.Id != usuario.Id, ct))
                e.Error("personal_id", "Ese personal ya tiene otro usuario activo. Desactívalo antes o elige otro personal.");
        }

        // Correos corporativos: entran con Microsoft (la contraseña no se usa). Otros dominios: contraseña
        // temporal que deben cambiar al entrar (la escribe el administrador o la genera el sistema).
        var esCorporativo = CuentasUsuario.EsCorporativo(email ?? usuario.Email, dominio);
        // Como Laravel, la contraseña no se recorta; vacía significa "no cambiarla".
        if (e.Tiene("password"))
        {
            clave = e.Texto("password");
            if (clave is not null && clave.Trim().Length == 0) clave = null;
            if (clave is not null && clave.Length < 6) e.Error("password", "El campo password debe tener al menos 6 caracteres.");
            else if (clave is not null && Encoding.UTF8.GetByteCount(clave) > 72) e.Error("password", "El campo password no debe superar 72 bytes.");
        }
        bool? activo = e.Tiene("activo") ? e.Booleano("activo") : null;
        var confirmarTraspaso = e.Booleano("confirmar_traspaso") ?? false;

        // role_id: con un valor reemplaza los roles; con null los quita (en Laravel null no hacía nada
        // al editar). Al crear, null o ausente deja al usuario sin rol, como en Laravel.
        var cambiaRol = e.Tiene("role_id");
        var roleId = cambiaRol ? e.Entero("role_id") : null;
        if (roleId is { } r && !await Db.Roles.AnyAsync(x => x.Id == r, ct)) e.Error("role_id", "El campo role_id seleccionado no es válido.");
        if (errores.Count > 0) return Invalido(errores);

        if (propio && activo == false) return Prohibido("No puedes desactivar tu propio usuario");
        if (propio && cambiaRol && !(usuario.UserRoles.Count == 1 && usuario.UserRoles[0].RoleId == roleId))
            return Prohibido("No puedes cambiar tus propios roles");
        if (roleId is { } rol && !await PuedeAsignarAsync([rol], ct)) return Prohibido("No puedes asignar un rol con permisos que tú no tienes");

        // Pasar a otra persona un usuario que ya se usó le atribuiría su historial (inspecciones, auditoría,
        // sesiones): en su lugar, el usuario se queda con su persona, inactivo, y se crea uno nuevo.
        if (!nuevo && fichaNueva is not null && usuario.PersonalId is { } personalAntes && personalAntes != fichaNueva.Id
            && await CuentasUsuario.TieneHistorialAsync(Db, usuario.Id, ct))
        {
            if (propio) return Prohibido("No puedes pasar tu propio usuario a otra persona.");
            if (email is not null && !string.Equals(email, usuario.Email, StringComparison.OrdinalIgnoreCase))
                return Invalido(new Dictionary<string, string[]> { ["personal_id"] = ["Cambia primero el correo y guarda; después cambia la persona."] });
            var nombreAntes = await Db.Personal.IgnoreQueryFilters().Where(p => p.Id == personalAntes).Select(p => p.Name).FirstOrDefaultAsync(ct);
            if (!confirmarTraspaso)
                return Conflict(new
                {
                    success = false,
                    error_code = "TRASPASO_REQUERIDO",
                    message = $"Este usuario ya tiene historial de {nombreAntes}. Se creará un usuario nuevo para {fichaNueva.Name} con el mismo correo "
                        + $"y rol; el actual quedará inactivo con el historial de {nombreAntes}.",
                    data = new { personal_anterior = new { id = personalAntes, name = nombreAntes }, personal_nuevo = new { id = fichaNueva.Id, name = fichaNueva.Name } },
                });
            return await TraspasarAsync(usuario, fichaNueva, personalAntes, roleId, dominio, ct);
        }

        if (name is not null) usuario.Name = name;
        if (email is not null && !string.Equals(email, usuario.Email, StringComparison.Ordinal))
        {
            if (!nuevo) usuario.MicrosoftId = null; // otro correo: se vuelve a vincular al entrar con Microsoft
            usuario.Email = email;
        }
        if (cambiaPersonal)
        {
            usuario.PersonalId = personalId;
            if (fichaNueva?.Name is { Length: > 0 } nombreFicha) usuario.Name = nombreFicha.Length > 255 ? nombreFicha[..255] : nombreFicha;
        }
        if (activo is { } a && a != usuario.Activo)
        {
            usuario.Activo = a;
            usuario.InactivadoAt = a ? null : DateTime.UtcNow;
        }

        string? claveGenerada = null;
        if (clave is not null && !esCorporativo)
        {
            usuario.Password = Privilegios.HashClave(clave);
            usuario.DebeCambiarClave = true;
        }
        else if (nuevo && !esCorporativo)
        {
            claveGenerada = CuentasUsuario.ClaveTemporal();
            usuario.Password = Privilegios.HashClave(claveGenerada);
            usuario.DebeCambiarClave = true;
        }
        else if (nuevo)
        {
            usuario.Password = CuentasInspector.ClaveAleatoria();
        }
        else if (clave is not null)
        {
            usuario.Password = Privilegios.HashClave(clave); // cuenta corporativa: solo sirve si es de emergencia
        }
        if (cambiaRol)
        {
            usuario.UserRoles.RemoveAll(ur => ur.RoleId != roleId);
            if (roleId is { } nuevoRol && usuario.UserRoles.Count == 0) usuario.UserRoles.Add(new UserRole { RoleId = nuevoRol });
        }

        // La ficha toma el correo de su usuario (el de acceso): avisos y acceso usan el mismo correo.
        if (usuario.Activo && usuario.PersonalId is { } fichaId && (nuevo || email is not null || cambiaPersonal))
        {
            var ficha = fichaNueva ?? await Db.Personal.FirstOrDefaultAsync(p => p.Id == fichaId, ct);
            if (ficha is { Cesado: 0 } && !string.Equals(ficha.CorreoEmpresa, usuario.Email, StringComparison.OrdinalIgnoreCase))
                await CuentasUsuario.CopiarCorreoAFichaAsync(Db, ficha, usuario.Email, ct);
        }

        if (nuevo) Db.Users.Add(usuario);
        // Una clave nueva cierra sus sesiones. Desactivar no las borra: el usuario ya no puede usar la app,
        // pero su teléfono aún puede subir lo que registró antes de la desactivación.
        var cerrar = !nuevo && clave is not null;
        await EnTransaccionAsync(async () =>
        {
            await Db.SaveChangesAsync(ct);
            if (cerrar) await CerrarSesionesAsync(usuario.Id, conservarActual: propio, ct);
        }, ct);
        // Sus apps abiertas comprueban la sesión al instante (y recargan roles y permisos).
        if (!nuevo) await avisos.RevisarSesionAsync(usuario.Id);

        var mensaje = nuevo ? "Usuario creado exitosamente" : "Usuario actualizado exitosamente";
        if (claveGenerada is not null)
        {
            var enviada = await CuentasUsuario.EnviarClaveTemporalAsync(servicios.GetRequiredService<Services.Notificaciones.IEnvioCorreo>(),
                servicios.GetRequiredService<Microsoft.Extensions.Options.IOptions<Services.Notificaciones.OpcionesCorreo>>().Value, usuario, claveGenerada,
                servicios.GetRequiredService<Microsoft.Extensions.Options.IOptions<Services.Notificaciones.OpcionesNotificaciones>>().Value.FrontendUrl,
                servicios.GetRequiredService<ILogger<UsuariosController>>(), ct);
            mensaje += enviada ? ". Se envió una contraseña temporal a su correo." : ". No se pudo enviar la contraseña temporal: usa «Enviar contraseña temporal».";
        }

        var data = UsuarioDto.Desde((await CargarAsync(usuario.Id, ct))!, incluirPersonal: false);
        return nuevo
            ? StatusCode(StatusCodes.Status201Created, new { success = true, message = mensaje, data })
            : Ok(new { success = true, message = mensaje, data });
    }

    /// <summary>Genera una contraseña temporal y la envía a su correo (correos de otros dominios o cuenta de emergencia).</summary>
    [HttpPost("usuarios/{id:long}/clave-temporal")]
    [RequierePermiso("users.update")]
    public async Task<IActionResult> ClaveTemporal(long id, [FromServices] Services.Notificaciones.IEnvioCorreo envio,
        [FromServices] Microsoft.Extensions.Options.IOptions<Services.Notificaciones.OpcionesCorreo> opcionesCorreo,
        [FromServices] Microsoft.Extensions.Options.IOptions<Services.Notificaciones.OpcionesNotificaciones> opcionesAvisos,
        [FromServices] Microsoft.Extensions.Options.IOptions<Services.Directorio.OpcionesDirectorio> opcionesDirectorio,
        [FromServices] ILogger<UsuariosController> log, CancellationToken ct)
    {
        var usuario = await Db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (usuario is null) return NoEncontrado("Usuario no encontrado");
        if (await SuperaAlActorAsync(usuario.Id, ct)) return Prohibido("No puedes modificar a un usuario con más permisos que los tuyos");
        if (CuentasUsuario.EsCorporativo(usuario.Email, opcionesDirectorio.Value.DominioCorporativo) && !usuario.Emergencia)
            return BadRequest(new { success = false, message = "Los correos corporativos entran con su cuenta de Microsoft: no usan contraseña." });

        var clave = CuentasUsuario.ClaveTemporal();
        usuario.Password = Privilegios.HashClave(clave);
        usuario.DebeCambiarClave = true;
        await EnTransaccionAsync(async () =>
        {
            await Db.SaveChangesAsync(ct);
            await CerrarSesionesAsync(usuario.Id, conservarActual: false, ct);
        }, ct);
        await avisos.RevisarSesionAsync(usuario.Id);
        var enviada = await CuentasUsuario.EnviarClaveTemporalAsync(envio, opcionesCorreo.Value, usuario, clave, opcionesAvisos.Value.FrontendUrl, log, ct,
            reenvio: true);
        return enviada
            ? Ok(new { success = true, message = $"Se envió una contraseña temporal a {usuario.Email}." })
            : StatusCode(StatusCodes.Status502BadGateway, new { success = false, message = "No se pudo enviar el correo. Revisa la configuración del correo en «Salud del sistema»." });
    }

    [HttpDelete("usuarios/{id:long}")]
    [RequierePermiso("users.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var usuario = await Db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (usuario is null) return NoEncontrado("Usuario no encontrado");
        if (usuario.Id == User.UserId()) return Prohibido("No puedes eliminar tu propio usuario");
        if (await SuperaAlActorAsync(usuario.Id, ct)) return Prohibido("No puedes eliminar a un usuario con más permisos que los tuyos");

        // IgnoreQueryFilters: también cuentan las inspecciones y registros borrados, que siguen en la tabla.
        if (await Db.Inspecciones.IgnoreQueryFilters().AnyAsync(i => i.UserId == id, ct)
            || await Db.Registros.IgnoreQueryFilters().AnyAsync(r => r.UserId == id, ct))
        {
            return BadRequest(new
            {
                success = false,
                message = "No se puede eliminar el usuario porque tiene inspecciones o registros. Desactívalo en su lugar.",
            });
        }

        Db.Users.Remove(usuario);
        await EnTransaccionAsync(async () =>
        {
            await CerrarSesionesAsync(id, conservarActual: false, ct);
            await Db.SaveChangesAsync(ct);
        }, ct);
        await avisos.RevisarSesionAsync(id);
        return Ok(new { success = true, message = "Usuario eliminado exitosamente" });
    }

    [HttpPost("usuarios/{id:long}/roles")]
    [RequierePermiso("users.update")]
    public async Task<IActionResult> AsignarRol(long id, [FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var (e, errores) = Leer(cuerpo);
        var roleId = e.Entero("role_id", requerido: true);
        if (roleId is { } r && !await Db.Roles.AnyAsync(x => x.Id == r, ct)) e.Error("role_id", "El campo role_id seleccionado no es válido.");
        return await CambiarRol(id, roleId, asignar: true, errores, ct);
    }

    [HttpDelete("usuarios/{id:long}/roles/{roleId:long}")]
    [RequierePermiso("users.update")]
    public async Task<IActionResult> QuitarRol(long id, long roleId, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        if (!await Db.Roles.AnyAsync(x => x.Id == roleId, ct)) errores["role_id"] = ["El campo role_id seleccionado no es válido."];
        return await CambiarRol(id, roleId, asignar: false, errores, ct);
    }

    private async Task<IActionResult> CambiarRol(long id, long? roleId, bool asignar, Dictionary<string, string[]> errores, CancellationToken ct)
    {
        var usuario = await Db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (usuario is null) return NoEncontrado("Usuario no encontrado");
        if (errores.Count > 0) return Invalido(errores);
        if (usuario.Id == User.UserId()) return Prohibido("No puedes cambiar tus propios roles");
        if (await SuperaAlActorAsync(usuario.Id, ct)) return Prohibido("No puedes modificar a un usuario con más permisos que los tuyos");

        var rol = roleId!.Value;
        if (asignar)
        {
            if (!await PuedeAsignarAsync([rol], ct)) return Prohibido("No puedes asignar un rol con permisos que tú no tienes");
            if (usuario.UserRoles.All(ur => ur.RoleId != rol)) usuario.UserRoles.Add(new UserRole { RoleId = rol });
        }
        else
        {
            usuario.UserRoles.RemoveAll(ur => ur.RoleId == rol);
        }
        await Db.SaveChangesAsync(ct);

        var data = UsuarioDto.Desde((await CargarAsync(id, ct))!, incluirPersonal: false);
        await avisos.RevisarSesionAsync(id);
        return Ok(new { success = true, message = asignar ? "Rol asignado exitosamente" : "Rol removido exitosamente", data });
    }

    /// <summary>
    /// Traspaso desde Usuarios: el usuario actual se queda con su persona y su historial, inactivo, y se crea
    /// uno nuevo para <paramref name="ficha"/> con el mismo correo y rol (o el rol elegido). Sus sesiones
    /// no se borran: el teléfono del anterior aún puede subir lo que registró antes (como en un cese).
    /// </summary>
    private async Task<IActionResult> TraspasarAsync(User usuario, Personal ficha, long personalAntes, long? roleId, string dominio,
        CancellationToken ct)
    {
        List<long> roles = roleId is { } r ? [r] : usuario.UserRoles.Select(ur => ur.RoleId).ToList();
        User? nuevo = null;
        string? clave = null;
        await EnTransaccionAsync(async () =>
        {
            (nuevo, clave) = await CuentasUsuario.TraspasarAsync(Db, usuario, ficha, roles, dominio, ct);
            await CuentasUsuario.CopiarCorreoAFichaAsync(Db, ficha, nuevo.Email, ct);
            await Db.SaveChangesAsync(ct);
        }, ct);
        await avisos.RevisarSesionAsync(usuario.Id);
        var servicios = HttpContext.RequestServices;
        var log = servicios.GetRequiredService<ILogger<UsuariosController>>();
        log.LogInformation("Usuario {UserId} pasó el correo del usuario {Anterior} (personal {Antes}) a un usuario nuevo {Nuevo} (personal {Ficha})",
            User.UserId(), usuario.Id, personalAntes, nuevo!.Id, ficha.Id);

        var mensaje = $"Se creó un usuario nuevo para {ficha.Name}; el anterior quedó inactivo con su historial.";
        if (clave is not null)
        {
            var enviada = await CuentasUsuario.EnviarClaveTemporalAsync(servicios.GetRequiredService<Services.Notificaciones.IEnvioCorreo>(),
                servicios.GetRequiredService<Microsoft.Extensions.Options.IOptions<Services.Notificaciones.OpcionesCorreo>>().Value, nuevo, clave,
                servicios.GetRequiredService<Microsoft.Extensions.Options.IOptions<Services.Notificaciones.OpcionesNotificaciones>>().Value.FrontendUrl,
                log, ct);
            mensaje += enviada ? " Se envió una contraseña temporal a su correo." : " No se pudo enviar la contraseña temporal: usa «Enviar contraseña temporal».";
        }
        var data = UsuarioDto.Desde((await CargarAsync(nuevo.Id, ct))!, incluirPersonal: false);
        return Ok(new
        {
            success = true, message = mensaje, data, traspaso = true, usuario_anterior_id = usuario.Id,
            pendientes_anterior = PendientesPersonal.Json(await PendientesPersonal.ResumenAsync(Db, personalAntes, ct)),
        });
    }

    private Task<User?> CargarAsync(long id, CancellationToken ct) =>
        Db.Users.AsNoTracking()
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role).ThenInclude(r => r!.RolePermissions).ThenInclude(rp => rp.Permission)
            .AsSplitQuery().FirstOrDefaultAsync(u => u.Id == id, ct);

    /// <summary>True si el usuario tiene algún permiso que el actor no tiene.</summary>
    private async Task<bool> SuperaAlActorAsync(long userId, CancellationToken ct)
    {
        var actor = Privilegios.DelActor(User);
        return !(await Privilegios.DeUsuarioAsync(Db, userId, ct)).IsSubsetOf(actor);
    }

    private async Task<bool> PuedeAsignarAsync(IEnumerable<long> roleIds, CancellationToken ct) =>
        (await Privilegios.DeRolesAsync(Db, roleIds, ct)).IsSubsetOf(Privilegios.DelActor(User));

    /// <summary>Transacción compatible con la estrategia de reintentos de SQL Server.</summary>
    private Task EnTransaccionAsync(Func<Task> trabajo, CancellationToken ct) =>
        Db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await Db.Database.BeginTransactionAsync(ct);
            await trabajo();
            await tx.CommitAsync(ct);
        });

    private async Task CerrarSesionesAsync(long userId, bool conservarActual, CancellationToken ct)
    {
        var actual = conservarActual ? User.TokenId() : 0;
        await Db.PersonalAccessTokens
            .Where(t => t.TokenableType == TokenService.TipoUsuario && t.TokenableId == userId && t.Id != actual)
            .ExecuteDeleteAsync(ct);
    }

    private static IEnumerable<KeyValuePair<string, object?>> Campos(UsuarioDto u) =>
    [
        new("id", u.Id), new("personal_id", u.PersonalId), new("name", u.Name), new("email", u.Email),
        new("microsoft_id", u.MicrosoftId), new("avatar", u.Avatar), new("activo", u.Activo),
        new("email_verified_at", u.EmailVerifiedAt), new("created_at", u.CreatedAt), new("updated_at", u.UpdatedAt),
        new("roles", u.Roles),
    ];

    private ObjectResult Prohibido(string mensaje) =>
        StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = mensaje });
}

/// <summary>
/// Roles y permisos (pantalla Roles y Permisos). Mismas rutas y JSON que RoleController de Laravel.
/// Ver pide roles.view (el formulario de usuarios también lo usa: basta users.create o users.update);
/// crear, editar y borrar, roles.create, roles.update y roles.delete.
///
/// Corregido respecto a Laravel:
/// - Nadie puede dar a un rol permisos que él no tiene.
/// - El rol Administrador conserva siempre todos los permisos.
/// - Los roles que usa el código (Administrador, Supervisor, Operador y Personal) no se renombran
///   ni se borran (antes Personal se podía borrar y Operador renombrar).
/// - Un rol con usuarios asignados no se borra: antes los usuarios se quedaban sin rol sin aviso.
/// - La descripción se valida contra el largo de la columna (antes daba error 500).
/// </summary>
public class RolesController(AppDbContext db) : CatalogoControllerBase(db)
{
    [HttpGet("roles")]
    [RequierePermiso("roles.view", "users.create", "users.update")]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        var roles = await Db.Roles.AsNoTracking().Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .OrderBy(r => r.Name).ThenBy(r => r.Id).AsSplitQuery().ToListAsync(ct);
        return Ok(new
        {
            success = true,
            data = roles.Select(r => new RolConPermisos(r.Id, r.Name, r.Description, Permisos(r), r.CreatedAt, r.UpdatedAt)),
        });
    }

    [HttpGet("roles/{id:long}")]
    [RequierePermiso("roles.view", "users.create", "users.update")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var r = await Db.Roles.AsNoTracking().Include(x => x.RolePermissions).ThenInclude(rp => rp.Permission)
            .AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return NoEncontrado("Rol no encontrado");
        var usuarios = await Db.UserRoles.CountAsync(ur => ur.RoleId == id, ct);
        return Ok(new { success = true, data = new RolDetalle(r.Id, r.Name, r.Description, Permisos(r), usuarios, r.CreatedAt, r.UpdatedAt) });
    }

    [HttpGet("permisos")]
    [RequierePermiso("roles.view")]
    public async Task<IActionResult> ListaPermisos(CancellationToken ct)
    {
        var data = await Db.Permissions.AsNoTracking().OrderBy(p => p.Resource).ThenBy(p => p.Action).ThenBy(p => p.Id)
            .Select(p => new PermisoSimple(p.Id, p.Name, p.Description, p.Resource, p.Action)).ToListAsync(ct);
        return Ok(new { success = true, data });
    }

    [HttpPost("roles")]
    [RequierePermiso("roles.create")]
    public Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(null, cuerpo, ct);

    [HttpPut("roles/{id:long}")]
    [RequierePermiso("roles.update")]
    public Task<IActionResult> Editar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(id, cuerpo, ct);

    private async Task<IActionResult> Guardar(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var nuevo = id is null;
        var rol = nuevo ? new Role() : await Db.Roles.Include(r => r.RolePermissions).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rol is null) return NoEncontrado("Rol no encontrado");

        var (e, errores) = Leer(cuerpo);
        string? name = null;
        if (nuevo || e.Tiene("name"))
        {
            name = e.Texto("name", requerido: true, max: 255)?.Trim();
            if (name is not null && await Db.Roles.AnyAsync(r => r.Name == name && r.Id != rol.Id, ct))
                e.Error("name", "El nombre ya está registrado.");
        }
        var cambiaDescripcion = e.Tiene("description");
        var descripcion = cambiaDescripcion ? e.Texto("description", max: 255)?.Trim() : null;

        List<long>? permisos = null;
        if (e.Tiene("permissions"))
        {
            var lista = e.Lista("permissions");
            if (lista is not null)
            {
                var leidos = new List<(int Indice, long? Valor)>();
                for (var i = 0; i < lista.Count; i++)
                {
                    var item = lista[i].Objeto;
                    long valor = 0;
                    var valido = (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out valor))
                        || (item.ValueKind == JsonValueKind.String && long.TryParse(item.GetString(), out valor));
                    leidos.Add((i, valido ? valor : null));
                }
                var candidatos = leidos.Where(x => x.Valor is not null).Select(x => x.Valor!.Value).Distinct().ToList();
                var existentes = (await Db.Permissions.Where(p => candidatos.Contains(p.Id)).Select(p => p.Id)
                    .ToListAsync(ct)).ToHashSet();
                foreach (var (indice, valor) in leidos.Where(x => x.Valor is null || !existentes.Contains(x.Valor.Value)))
                    errores[$"permissions.{indice}"] = [$"El campo permissions.{indice} seleccionado no es válido."];
                permisos = candidatos.Where(existentes.Contains).ToList();
            }
        }
        if (errores.Count > 0) return Invalido(errores);

        if (!nuevo && name is not null && name != rol.Name && Privilegios.RolesDelSistema.Contains(rol.Name))
            return Prohibido("No se puede renombrar un rol del sistema");
        if (permisos is not null)
        {
            var actuales = rol.RolePermissions.Select(rp => rp.PermissionId).ToHashSet();
            var agregados = permisos.Where(p => !actuales.Contains(p)).ToList();
            var nombres = await Db.Permissions.Where(p => agregados.Contains(p.Id)).Select(p => p.Name).ToListAsync(ct);
            if (!nombres.ToHashSet().IsSubsetOf(Privilegios.DelActor(User)))
                return Prohibido("No puedes dar a un rol permisos que tú no tienes");
            if (!nuevo && rol.Name == Privilegios.RolAdministrador && actuales.Except(permisos).Any())
                return Prohibido("No se pueden quitar permisos al rol Administrador");
        }

        if (name is not null) rol.Name = name;
        if (cambiaDescripcion) rol.Description = descripcion;
        if (permisos is not null)
        {
            rol.RolePermissions.RemoveAll(rp => !permisos.Contains(rp.PermissionId));
            foreach (var p in permisos.Where(p => rol.RolePermissions.All(rp => rp.PermissionId != p)))
                rol.RolePermissions.Add(new RolePermission { PermissionId = p });
        }
        if (nuevo) Db.Roles.Add(rol);
        await Db.SaveChangesAsync(ct);

        var guardado = await Db.Roles.AsNoTracking().Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .AsSplitQuery().FirstAsync(r => r.Id == rol.Id, ct);
        var data = new RolGuardado(guardado.Id, guardado.Name, guardado.Description, guardado.CreatedAt, guardado.UpdatedAt,
            guardado.RolePermissions.Where(rp => rp.Permission is not null).OrderBy(rp => rp.PermissionId)
                .Select(rp => new PermissionDto(rp.Permission!.Id, rp.Permission.Name, rp.Permission.Description,
                    rp.Permission.Resource, rp.Permission.Action, rp.Permission.CreatedAt, rp.Permission.UpdatedAt,
                    new PivotRolePermission(rp.RoleId, rp.PermissionId)))
                .ToList());
        return nuevo
            ? StatusCode(StatusCodes.Status201Created, new { success = true, message = "Rol creado exitosamente", data })
            : Ok(new { success = true, message = "Rol actualizado exitosamente", data });
    }

    [HttpDelete("roles/{id:long}")]
    [RequierePermiso("roles.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var rol = await Db.Roles.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rol is null) return NoEncontrado("Rol no encontrado");
        if (Privilegios.RolesDelSistema.Contains(rol.Name)) return Prohibido("No se puede eliminar un rol del sistema");
        var usuarios = await Db.UserRoles.CountAsync(ur => ur.RoleId == id, ct);
        if (usuarios > 0)
        {
            return BadRequest(new
            {
                success = false,
                message = $"No se puede eliminar el rol porque tiene {usuarios} usuario(s) asignado(s)",
            });
        }
        Db.Roles.Remove(rol);
        await Db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Rol eliminado exitosamente" });
    }

    private static List<PermisoSimple> Permisos(Role r) =>
        r.RolePermissions.Where(rp => rp.Permission is not null).OrderBy(rp => rp.PermissionId)
            .Select(rp => new PermisoSimple(rp.Permission!.Id, rp.Permission.Name, rp.Permission.Description,
                rp.Permission.Resource, rp.Permission.Action))
            .ToList();

    private ObjectResult Prohibido(string mensaje) =>
        StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = mensaje });
}

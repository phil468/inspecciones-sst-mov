using System.Security.Cryptography;
using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Notificaciones;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>Usuario en las respuestas de personal (sin contraseña). Roles solo cuando Laravel los cargaba.</summary>
public record UsuarioCuenta(long Id, long? PersonalId, string Name, string Email, string? MicrosoftId, string? Avatar,
    bool Activo, DateTime? EmailVerifiedAt, DateTime? CreatedAt, DateTime? UpdatedAt)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<RolSimple>? Roles { get; init; }

    /// <summary>Nombre y DNI del personal vinculado (si se cargó).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public object? Personal { get; init; }
    public bool DebeCambiarClave { get; init; }
    public string? EmailAnterior { get; init; }

    public static UsuarioCuenta De(User u, bool conRoles = false) =>
        new(u.Id, u.PersonalId, u.Name, u.Email, u.MicrosoftId, u.Avatar, u.Activo, u.EmailVerifiedAt, u.CreatedAt, u.UpdatedAt)
        {
            Personal = u.Personal is { } p ? new { id = p.Id, name = p.Name, dni = p.Dni, cesado = p.Cesado == 1 } : null,
            DebeCambiarClave = u.DebeCambiarClave,
            EmailAnterior = u.EmailAnterior,
            Roles = conRoles
                ? u.UserRoles.Where(r => r.Role != null).OrderBy(r => r.RoleId)
                    .Select(r => new RolSimple(r.Role!.Id, r.Role.Name, r.Role.Description, r.Role.CreatedAt,
                        r.Role.UpdatedAt, new PivotUserRole(r.UserId, r.RoleId))).ToList()
                : null,
        };
}

public record RolSimple(long Id, string Name, string? Description, DateTime? CreatedAt, DateTime? UpdatedAt, PivotUserRole Pivot);

/// <summary>
/// Mantenimiento de personal. Equivale a PersonalController de Laravel, salvo la sincronización con
/// la API externa (sync-from-api y sync-status), que se migra aparte.
///
/// Corregido respecto a Laravel:
/// - Ver la lista o el detalle pide personal.view. Antes cualquier usuario autenticado descargaba
///   el DNI, correo y celular de todo el personal.
/// - validar-notificacion pide los mismos permisos que ver datos personales en el catálogo.
/// - Solo se guardan los campos conocidos, validados; antes se asignaba lo que llegara.
/// - En asegurar-acceso, quien no tiene personal.update solo cambia correos de personas sin cuenta o con
///   cuenta de rol Personal; nunca el usuario de acceso de un administrador, supervisor o inspector.
/// - Al marcar inspector a alguien con rol Personal, el rol pasa a Operador. En Laravel ese paso
///   fallaba en silencio (syncRoles no existe en el modelo User).
/// </summary>
public class PersonalController(AppDbContext db) : CatalogoControllerBase(db)
{
    /// <summary>Columnas por las que se puede ordenar (Laravel aceptaba cualquier texto).</summary>
    private static readonly Dictionary<string, string> Orden = new(StringComparer.Ordinal)
    {
        ["name"] = "Name", ["dni"] = "Dni", ["nombres"] = "Nombres", ["apellido_paterno"] = "ApellidoPaterno",
        ["apellido_materno"] = "ApellidoMaterno", ["correo_empresa"] = "CorreoEmpresa", ["id"] = "Id",
        ["fecha_ingreso"] = "FechaIngreso", ["fecha_cese"] = "FechaCese", ["created_at"] = "CreatedAt",
        ["updated_at"] = "UpdatedAt", ["empresa_id"] = "EmpresaId", ["area_id"] = "AreaId", ["cargo_id"] = "CargoId",
    };

    private IQueryable<Personal> ConRelaciones(bool conJefe = true)
    {
        var q = Db.Personal.AsNoTracking()
            .Include(p => p.Empresa).Include(p => p.Area).Include(p => p.Cargo)
            .Include(p => p.TipoDeTrabajador).Include(p => p.TipoDePersonal).Include(p => p.Planilla);
        return conJefe ? q.Include(p => p.Jefe) : q;
    }

    [HttpGet("personal")]
    [RequierePermiso("personal.view")]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        var query = Request.Query;
        var q = ConRelaciones();
        long? Id(string campo) => long.TryParse(query[campo].ToString(), out var n) ? n : null;
        if (query.ContainsKey("empresa_id")) { var v = Id("empresa_id"); q = q.Where(p => p.EmpresaId == v); }
        if (query.ContainsKey("area_id")) { var v = Id("area_id"); q = q.Where(p => p.AreaId == v); }
        if (query.ContainsKey("cargo_id")) { var v = Id("cargo_id"); q = q.Where(p => p.CargoId == v); }
        if (query["activo"] == "1") q = q.Where(p => p.Estado == 1 && p.Cesado == 0);
        if (query["cesado"] == "1") q = q.Where(p => p.Cesado == 1);
        if (query["inspector"] == "1") q = q.Where(p => p.Inspector);
        if (query.TryGetValue("search", out var buscar) && buscar.ToString().Length > 0)
        {
            var texto = buscar.ToString();
            q = q.Where(p => p.Name!.Contains(texto) || p.Dni!.Contains(texto) || p.CorreoEmpresa!.Contains(texto));
        }

        var columna = Orden.GetValueOrDefault(query["sort_by"].ToString(), "Name");
        var descendente = string.Equals(query["sort_order"], "desc", StringComparison.OrdinalIgnoreCase);
        q = descendente
            ? q.OrderByDescending(p => EF.Property<object>(p, columna)).ThenBy(p => p.Id)
            : q.OrderBy(p => EF.Property<object>(p, columna)).ThenBy(p => p.Id);

        var porPagina = int.TryParse(query["per_page"], out var pp) ? pp : -1;
        if (porPagina == -1)
        {
            var todos = await q.AsSplitQuery().ToListAsync(ct);
            return Ok(new { success = true, data = todos.Select(p => Catalogo.Personal(p, conJefe: true)) });
        }

        porPagina = Math.Clamp(porPagina, 1, 1000);
        var pagina = Math.Max(1, int.TryParse(query["page"], out var pg) ? pg : 1);
        var total = await q.CountAsync(ct);
        var items = await q.Skip((pagina - 1) * porPagina).Take(porPagina).AsSplitQuery().ToListAsync(ct);
        return Ok(new
        {
            success = true,
            data = items.Select(p => Catalogo.Personal(p, conJefe: true)),
            pagination = new
            {
                total,
                current_page = pagina,
                last_page = Math.Max(1, (int)Math.Ceiling(total / (double)porPagina)),
                per_page = porPagina,
            },
        });
    }

    [HttpGet("personal/{id:long}")]
    [RequierePermiso("personal.view")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var p = await ConRelaciones().FirstOrDefaultAsync(x => x.Id == id, ct);
        return p is null ? NoEncontrado("Personal no encontrado") : Ok(new { success = true, data = Catalogo.Personal(p, conJefe: true) });
    }

    [HttpPost("personal")]
    [RequierePermiso("personal.create")]
    public Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(null, cuerpo, ct);

    [HttpPut("personal/{id:long}")]
    [RequierePermiso("personal.update")]
    public Task<IActionResult> Editar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(id, cuerpo, ct);

    private async Task<IActionResult> Guardar(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var personal = id is null ? new Personal() : await Db.Personal.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (personal is null) return NoEncontrado("Personal no encontrado");
        var correoAntes = personal.CorreoEmpresa;

        var (e, errores) = Leer(cuerpo);
        var dni = e.Texto("dni", requerido: true, max: 100);
        if (dni is not null && await Db.Personal.IgnoreQueryFilters().AnyAsync(p => p.Dni == dni && p.Id != personal.Id, ct))
            e.Error("dni", "El valor del campo dni ya está en uso.");
        var nombres = e.Texto("nombres", requerido: true, max: 250);
        var paterno = e.Texto("apellido_paterno", requerido: true, max: 250);
        var materno = e.Texto("apellido_materno", max: 250);

        async Task<long?> Fk<T>(string campo, IQueryable<T> tabla) where T : EntidadBase
        {
            var valor = e.Entero(campo);
            await Existe(e, campo, valor, tabla, ct);
            return valor;
        }
        if (e.Tiene("empresa_id")) personal.EmpresaId = await Fk("empresa_id", Db.Empresas);
        if (e.Tiene("area_id")) personal.AreaId = await Fk("area_id", Db.Areas);
        if (e.Tiene("cargo_id")) personal.CargoId = await Fk("cargo_id", Db.Cargos);
        if (e.Tiene("tipo_de_trabajador_id")) personal.TipoDeTrabajadorId = await Fk("tipo_de_trabajador_id", Db.TiposDeTrabajador);
        if (e.Tiene("tipo_de_personal_id")) personal.TipoDePersonalId = await Fk("tipo_de_personal_id", Db.TiposDePersonal);
        if (e.Tiene("planilla_id")) personal.PlanillaId = await Fk("planilla_id", Db.Planillas);
        if (e.Tiene("reporta_a"))
        {
            personal.ReportaA = await Fk("reporta_a", Db.Personal);
            if (id is not null && personal.ReportaA == id) e.Error("reporta_a", "Una persona no puede reportarse a sí misma.");
        }

        var inspector = e.Tiene("inspector") ? e.Booleano("inspector") : null;
        if (e.Tiene("correo_empresa") || inspector is true)
        {
            var correo = e.Texto("correo_empresa", requerido: inspector is true, max: 250)?.Trim().ToLowerInvariant();
            // El correo del personal acepta cualquier dominio (contratistas, etc.).
            if (correo is not null && !EsCorreo(correo)) e.Error("correo_empresa", "El campo correo_empresa debe ser una dirección de correo válida.");
            personal.CorreoEmpresa = correo;
        }
        if (e.Tiene("celular_empresa")) personal.CelularEmpresa = e.Texto("celular_empresa", max: 250);
        if (e.Tiene("genero")) personal.Genero = e.Texto("genero", max: 1);
        if (e.Tiene("sexo")) personal.Sexo = e.Texto("sexo", max: 1);
        if (e.Tiene("fecha_ingreso")) personal.FechaIngreso = e.Fecha("fecha_ingreso") is { } fi ? Fechas.Dia(fi) : null;
        if (e.Tiene("fecha_cese")) personal.FechaCese = e.Fecha("fecha_cese") is { } fc ? Fechas.Dia(fc) : null;
        static byte B(bool? v, byte actual) => v is null ? actual : (byte)(v.Value ? 1 : 0);
        if (e.Tiene("estado")) personal.Estado = B(e.Booleano("estado"), personal.Estado);
        if (e.Tiene("seleccionado")) personal.Seleccionado = B(e.Booleano("seleccionado"), personal.Seleccionado);
        if (e.Tiene("cesado")) personal.Cesado = B(e.Booleano("cesado"), personal.Cesado);
        if (e.Tiene("importado")) personal.Importado = e.Booleano("importado") is { } imp ? (byte)(imp ? 1 : 0) : null;
        if (inspector is not null && inspector.Value != personal.Inspector)
        {
            // Cambio hecho a mano: la tarea del directorio ya no lo toca. Si se quita una marca que
            // puso el área (SSOMAC), queda excluida para que la tarea no la vuelva a poner.
            var areas = HttpContext.RequestServices
                .GetRequiredService<Microsoft.Extensions.Options.IOptions<Services.Directorio.OpcionesDirectorio>>().Value;
            personal.InspectorOrigen = !inspector.Value
                && (personal.InspectorOrigen == OrigenInspector.Automatico || areas.EsAreaInspectora(personal.AreaDirectorio))
                ? OrigenInspector.Excluido : null;
            personal.Inspector = inspector.Value;
        }

        // Al inspector se le vincula la cuenta de su correo: si esa cuenta está en uso por otra persona,
        // se quedaría sin cuenta propia sin que nadie lo note. Si es de un cesado o está inactiva, pasa a él.
        if (personal.Inspector && !string.IsNullOrEmpty(personal.CorreoEmpresa) && !errores.ContainsKey("correo_empresa"))
        {
            var otra = await Db.Users.Include(u => u.Personal)
                .FirstOrDefaultAsync(u => u.Email == personal.CorreoEmpresa && u.PersonalId != null && u.PersonalId != personal.Id, ct);
            if (otra is not null && (await CuentasUsuario.OcupacionAsync(Db, otra, ct)).Ocupado)
            {
                var p = otra.Personal;
                var quien = !string.IsNullOrWhiteSpace(p?.Name) ? p.Name
                    : $"{p?.Nombres} {p?.ApellidoPaterno}".Trim() is { Length: > 0 } n ? n : $"DNI {p?.Dni}";
                e.Error("correo_empresa", $"El correo ya pertenece a la cuenta de {quien}. Usa otro correo para este inspector.");
            }
        }

        // El correo de la ficha es también el de acceso de su usuario: cambian juntos (ver CambiarCorreoAsync).
        var cambiaCorreo = id is not null && !errores.ContainsKey("correo_empresa")
            && !string.Equals(correoAntes, personal.CorreoEmpresa, StringComparison.OrdinalIgnoreCase);
        User? cuenta = null;
        if (cambiaCorreo)
        {
            cuenta = await Db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
                .Where(u => u.PersonalId == personal.Id && u.Activo).OrderBy(u => u.Id).FirstOrDefaultAsync(ct);
            if (cuenta is not null)
            {
                if (string.IsNullOrEmpty(personal.CorreoEmpresa))
                    e.Error("correo_empresa", $"Esta persona entra al sistema con {cuenta.Email}: su correo no puede quedar vacío. Para quitarle el acceso, desactiva su usuario en Usuarios.");
                else if (!Inspecciones.EsAdministrador(User) && cuenta.UserRoles.Any(r => r.Role?.Name is not ("Personal" or "Operador")))
                    e.Error("correo_empresa", "Este correo es el usuario de acceso de una cuenta con permisos de gestión (por ejemplo, supervisor). Solo un administrador puede cambiarlo.");
                else if (await Db.Users.FirstOrDefaultAsync(u => u.Email == personal.CorreoEmpresa && u.Id != cuenta.Id, ct) is { } otro
                    && await CuentasUsuario.OcupacionAsync(Db, otro, ct) is { Ocupado: true } ocupacion)
                    e.Error("correo_empresa", $"El correo ya es el usuario de {ocupacion.Persona ?? otro.Name}. Cámbialo primero en su ficha o desactiva su usuario.");
            }
        }

        if (errores.Count > 0)
            return UnprocessableEntity(new { success = false, message = "Errores de validación", errors = Limpios(errores) });

        personal.Dni = dni;
        personal.Nombres = nombres;
        personal.ApellidoPaterno = paterno;
        personal.ApellidoMaterno = materno;
        personal.Name = $"{nombres} {paterno} {materno}".Trim();
        var nuevo = id is null;
        if (nuevo) Db.Personal.Add(personal);
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Dos envíos con el mismo DNI a la vez: el índice único rechaza el segundo.
            Db.Entry(personal).State = nuevo ? EntityState.Detached : EntityState.Unchanged;
            if (!await Db.Personal.IgnoreQueryFilters().AnyAsync(p => p.Dni == dni && p.Id != personal.Id, ct)) throw;
            return UnprocessableEntity(new
            {
                success = false, message = "Errores de validación",
                errors = new Dictionary<string, string[]> { ["dni"] = ["El valor del campo dni ya está en uso."] },
            });
        }

        // Con usuario: su correo de acceso cambia junto con el de la ficha. Sin usuario: si ya existe uno con
        // ese correo, se le vincula esta ficha. El nombre del usuario sigue al de la ficha.
        string? accion;
        User? anterior = null;
        var accesoPendiente = false;
        if (cuenta is not null && personal.CorreoEmpresa is { } correoNuevo)
        {
            try
            {
                var rc = await CuentasUsuario.CambiarCorreoAsync(Db, cuenta, personal, correoNuevo, DominioCorporativo, ct);
                await Db.SaveChangesAsync(ct);
                (accion, anterior, accesoPendiente) = ("correo_actualizado", rc.Anterior, rc.Pendiente);
                HttpContext.RequestServices.GetRequiredService<ILogger<PersonalController>>().LogInformation(
                    "Usuario {UserId} cambió el correo del personal {PersonalId} y de su usuario {Cuenta}: {Anterior} → {Nuevo}",
                    User.UserId(), personal.Id, cuenta.Id, correoAntes ?? "(vacío)", correoNuevo);
            }
            catch (ConflictoCorreo)
            {
                accion = "correo_de_otra_persona"; // otro lo tomó entre la validación y el guardado
            }
        }
        else (accion, anterior) = await CuentasUsuario.VincularExistenteAsync(Db, personal, DominioCorporativo, ct);
        await CuentasUsuario.SincronizarNombreAsync(Db, personal, ct);
        if (personal.Inspector && !string.IsNullOrEmpty(personal.CorreoEmpresa))
            accion = await CuentasInspector.AsegurarAsync(Db, personal, soloCuentaLibre: false, ct);

        var data = await ConRelaciones(conJefe: false).FirstAsync(x => x.Id == personal.Id, ct);
        var cuerpoRespuesta = new
        {
            success = true,
            message = nuevo ? "Personal creado exitosamente"
                : accion == "correo_actualizado" ? "Personal actualizado; su usuario ahora entra con " + personal.CorreoEmpresa
                : "Personal actualizado exitosamente",
            usuario_accion = accion,
            // Pasó de correo corporativo a otro dominio: hay que enviarle una contraseña temporal.
            acceso_pendiente = accesoPendiente,
            // Su correo era de otra persona (cesada): sus hallazgos abiertos se pueden pasar a esta.
            pendientes_anterior = anterior?.PersonalId is { } pa ? PendientesPersonal.Json(await PendientesPersonal.ResumenAsync(Db, pa, ct)) : null,
            data = Catalogo.Personal(data, conJefe: false),
        };
        return nuevo ? StatusCode(StatusCodes.Status201Created, cuerpoRespuesta) : Ok(cuerpoRespuesta);
    }

    [HttpDelete("personal/{id:long}")]
    [RequierePermiso("personal.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var personal = await Db.Personal.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (personal is null) return NoEncontrado("Personal no encontrado");
        personal.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Personal eliminado exitosamente" });
    }

    [HttpPost("personal/{id:long}/marcar-cesado")]
    [RequierePermiso("personal.update")]
    public async Task<IActionResult> MarcarCesado(long id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement cuerpo, CancellationToken ct)
    {
        var personal = await Db.Personal.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (personal is null) return NoEncontrado("Personal no encontrado");
        var (e, errores) = Leer(cuerpo);
        var fecha = e.Fecha("fecha_cese");
        if (errores.Count > 0)
            return UnprocessableEntity(new { success = false, message = "Errores de validación", errors = Limpios(errores) });

        personal.Cesado = 1;
        personal.FechaCese = fecha is { } f ? Fechas.Dia(f) : DateOnly.FromDateTime(DateTime.UtcNow);
        await Db.SaveChangesAsync(ct);
        // Quien cesa deja de entrar: su usuario queda inactivo (el correo podrá pasar a su reemplazo).
        var inactivados = await CuentasUsuario.InactivarDePersonalAsync(Db, [personal.Id],
            HttpContext.RequestServices.GetService<IAvisosEnVivo>(), ct);
        return Ok(new
        {
            success = true,
            message = inactivados.Count > 0 ? "Personal marcado como cesado; su usuario quedó inactivo" : "Personal marcado como cesado",
            data = PersonalDto.Desde(personal),
        });
    }

    [HttpPost("personal/{id:long}/reactivar")]
    [RequierePermiso("personal.update")]
    public async Task<IActionResult> Reactivar(long id, CancellationToken ct)
    {
        var personal = await Db.Personal.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (personal is null) return NoEncontrado("Personal no encontrado");
        personal.Cesado = 0;
        personal.FechaCese = null;
        await Db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Personal reactivado exitosamente", data = PersonalDto.Desde(personal) });
    }

    /// <summary>Si la persona tiene correo y cuenta, para avisarle. Lo usa el formulario de inspección.</summary>
    /// <summary>
    /// La sincronización con la API externa de personal está pendiente: antes hay que rotar su
    /// credencial. Mientras tanto se responde 501 con un mensaje claro (antes la app veía un 405).
    /// </summary>
    [HttpPost("personal/sync-from-api")]
    [HttpGet("personal/sync-status")]
    [RequierePermiso("personal.sync")]
    public IActionResult SincronizacionExterna() => StatusCode(StatusCodes.Status501NotImplemented, new
    {
        success = false,
        message = "La sincronización con el sistema de personal aún no está disponible. Puedes crear y editar el personal manualmente.",
    });

    [HttpGet("personal/{id:long}/validar-notificacion")]
    public async Task<IActionResult> ValidarParaNotificacion(long id, CancellationToken ct)
    {
        if (!SyncController.PermisosDatosPersonales.Any(User.TienePermiso))
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "No tienes permiso para realizar esta acción" });

        var personal = await Db.Personal.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (personal is null) return NoEncontrado("Personal no encontrado");
        var usuario = await Db.Users.AsNoTracking().Where(u => u.PersonalId == id).OrderBy(u => u.Id).FirstOrDefaultAsync(ct);

        return Ok(new
        {
            success = true,
            data = new
            {
                personal_id = personal.Id,
                nombre_completo = personal.Name,
                correo_empresa = personal.CorreoEmpresa,
                tiene_correo = !string.IsNullOrEmpty(personal.CorreoEmpresa),
                tiene_usuario = usuario is not null,
                usuario = usuario is null ? null : new { id = usuario.Id, name = usuario.Name, email = usuario.Email, activo = usuario.Activo },
            },
        });
    }

    /// <summary>
    /// Estado del acceso al sistema de cada persona (pantalla de Personal): sin_correo, microsoft (correo
    /// corporativo), sin_acceso (correo de otro dominio sin usuario activo), pendiente (no ha cambiado su
    /// contraseña temporal) o con_acceso. Con ?ids=1,2 solo esas personas.
    /// </summary>
    [HttpGet("personal/accesos")]
    [RequierePermiso("personal.view")]
    public async Task<IActionResult> Accesos(CancellationToken ct)
    {
        var ids = Request.Query["ids"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => long.TryParse(x, out var n) ? n : 0).Where(n => n > 0).ToList();
        var personas = Db.Personal.AsNoTracking();
        if (ids.Count > 0) personas = personas.Where(p => ids.Contains(p.Id));
        var fichas = await personas.Select(p => new { p.Id, p.CorreoEmpresa }).ToListAsync(ct);
        var cuentas = await Db.Users.AsNoTracking().Where(u => u.Activo && u.PersonalId != null
                && (ids.Count == 0 || ids.Contains(u.PersonalId!.Value)))
            .Select(u => new { u.Id, u.PersonalId, u.Email, u.DebeCambiarClave, Roles = u.UserRoles.Select(r => r.Role!.Name).ToList() })
            .ToListAsync(ct);
        var porPersona = cuentas.GroupBy(c => c.PersonalId!.Value).ToDictionary(g => g.Key, g => g.OrderBy(c => c.Id).First());
        var dominio = DominioCorporativo;

        var data = fichas.Select(p =>
        {
            porPersona.TryGetValue(p.Id, out var u);
            var correo = u?.Email ?? p.CorreoEmpresa;
            var estado = string.IsNullOrWhiteSpace(correo) ? "sin_correo"
                : CuentasUsuario.EsCorporativo(correo, dominio) ? "microsoft"
                : u is null ? "sin_acceso"
                : u.DebeCambiarClave ? "pendiente"
                : "con_acceso";
            return new { personal_id = p.Id, estado, usuario_id = u?.Id, email = u?.Email, roles = u?.Roles ?? [] };
        });
        return Ok(new { success = true, data });
    }

    /// <summary>
    /// Genera una nueva contraseña temporal para el usuario de una persona y la envía a su correo.
    /// El administrador (users.update) puede hacerlo siempre que el correo no sea corporativo. Quien gestiona
    /// personal o el supervisor, solo si la cuenta aún no tiene contraseña propia y es de Personal u Operador.
    /// </summary>
    [HttpPost("personal/{id:long}/reenviar-acceso")]
    public async Task<IActionResult> ReenviarAcceso(long id,
        [FromServices] ILogger<PersonalController> log, [FromServices] IEnvioCorreo envio,
        [FromServices] IOptions<OpcionesCorreo> opcionesCorreo, [FromServices] IOptions<OpcionesNotificaciones> opcionesAvisos,
        CancellationToken ct)
    {
        var admin = User.TienePermiso("users.update");
        if (!admin && !User.TienePermiso("personal.update") && !User.IsInRole("Supervisor"))
            return DenegarGestionDeCuentas();

        var usuario = await Db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
            .Where(u => u.PersonalId == id && u.Activo).OrderBy(u => u.Id).FirstOrDefaultAsync(ct);
        if (usuario is null)
            return NoEncontrado("Esta persona no tiene un usuario activo. Usa «Dar acceso y enviar contraseña».");
        if (CuentasUsuario.EsCorporativo(usuario.Email, DominioCorporativo))
            return BadRequest(new { success = false, message = "Los correos corporativos entran con su cuenta de Microsoft: no usan contraseña." });
        if (!admin)
        {
            var soloTrabajo = usuario.UserRoles.All(r => r.Role?.Name is "Personal" or "Operador");
            if (!usuario.DebeCambiarClave || !soloTrabajo)
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    message = "Esta persona ya tiene su propia contraseña. Solo un administrador puede restablecerla desde Usuarios.",
                });
        }

        var clave = CuentasUsuario.ClaveTemporal();
        usuario.Password = Privilegios.HashClave(clave);
        usuario.DebeCambiarClave = true;
        await Db.SaveChangesAsync(ct);
        // La contraseña anterior deja de servir: se cierran sus sesiones.
        await Db.PersonalAccessTokens
            .Where(t => t.TokenableType == TokenService.TipoUsuario && t.TokenableId == usuario.Id)
            .ExecuteDeleteAsync(ct);
        log.LogInformation("Usuario {UserId} reenvió la contraseña temporal del usuario {Destino} (personal {PersonalId})",
            User.UserId(), usuario.Id, id);

        var enviada = await CuentasUsuario.EnviarClaveTemporalAsync(envio, opcionesCorreo.Value, usuario, clave,
            opcionesAvisos.Value.FrontendUrl, log, ct, reenvio: true);
        return enviada
            ? Ok(new { success = true, message = $"Se envió una contraseña temporal a {usuario.Email}." })
            : StatusCode(StatusCodes.Status502BadGateway, new { success = false, message = "No se pudo enviar el correo. Revisa la configuración del correo en «Salud del sistema»." });
    }

    /// <summary>Hallazgos abiertos donde la persona es responsable (para ofrecer pasarlos a su reemplazo).</summary>
    [HttpGet("personal/{id:long}/pendientes")]
    [RequierePermiso("personal.view")]
    public async Task<IActionResult> Pendientes(long id, CancellationToken ct)
    {
        if (!await Db.Personal.IgnoreQueryFilters().AnyAsync(p => p.Id == id, ct)) return NoEncontrado("Personal no encontrado");
        var r = await PendientesPersonal.ResumenAsync(Db, id, ct);
        return Ok(new { success = true, data = PendientesPersonal.Json(r ?? new ResumenPendientes(id, null, 0, 0)) });
    }

    /// <summary>
    /// Pasa los hallazgos abiertos de esta persona (por lo general, alguien que cesó) a otra persona vigente.
    /// El historial cerrado no cambia. Cuerpo: { "a_personal_id": 123 }.
    /// </summary>
    [HttpPost("personal/{id:long}/traspasar-pendientes")]
    [RequierePermiso("personal.update")]
    public async Task<IActionResult> TraspasarPendientes(long id, [FromBody] JsonElement cuerpo, [FromServices] ILogger<PersonalController> log,
        [FromServices] INotificador notificador, CancellationToken ct)
    {
        var (e, errores) = Leer(cuerpo);
        var destinoId = e.Entero("a_personal_id");
        if (destinoId is null) e.Error("a_personal_id", "Elige a la persona que recibirá los pendientes.");
        else if (destinoId == id) e.Error("a_personal_id", "Elige a otra persona.");
        if (errores.Count > 0)
            return UnprocessableEntity(new { success = false, message = errores.First().Value[0], errors = Limpios(errores) });

        var desde = await Db.Personal.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (desde is null) return NoEncontrado("Personal no encontrado");
        var hacia = await Db.Personal.FirstOrDefaultAsync(p => p.Id == destinoId, ct);
        if (hacia is null) return NoEncontrado("La persona que recibirá los pendientes no existe.");
        if (hacia.Cesado == 1)
            return UnprocessableEntity(new { success = false, message = "La persona que recibirá los pendientes está cesada." });

        var (n, inspecciones) = await PendientesPersonal.TraspasarAsync(Db, HttpContext, desde, hacia, ct);
        log.LogInformation("Usuario {UserId} pasó {N} hallazgos abiertos del personal {Desde} al {Hacia}", User.UserId(), n, desde.Id, hacia.Id);

        // Aviso al nuevo responsable: un correo «Hallazgos pendientes» por inspección (queda en el
        // historial de avisos). Si falla, el traspaso ya está hecho: solo se registra.
        var avisados = 0;
        foreach (var inspeccionId in inspecciones)
        {
            try { avisados += (await notificador.NotificarTraspasoAsync(inspeccionId, hacia.Id, ct)).Enviadas; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudo avisar el traspaso de la inspección {InspeccionId} al personal {Hacia}", inspeccionId, hacia.Id);
            }
        }
        return Ok(new
        {
            success = true,
            message = n == 0 ? $"{desde.Name} no tiene hallazgos abiertos."
                : $"Se pasaron {n} hallazgo{(n == 1 ? "" : "s")} abierto{(n == 1 ? "" : "s")} de {desde.Name} a {hacia.Name}."
                  + (avisados > 0 ? " Se le avisó por correo." : " No se le pudo avisar por correo (revisa que tenga correo)."),
            data = new { traspasados = n, avisos = avisados },
        });
    }

    private ObjectResult DenegarGestionDeCuentas() => StatusCode(StatusCodes.Status403Forbidden, new
    {
        success = false,
        message = "No tienes permiso para modificar cuentas de usuario. Contacta a un administrador.",
    });

    /// <summary>
    /// Da acceso al sistema a una persona: registra su correo y crea o vincula su cuenta.
    ///
    /// Quien arma inspecciones (sin personal.update) puede poner o cambiar el correo de personas sin
    /// cuenta o con cuenta de solo rol Personal (las que crea este mismo método). No puede tocar cuentas
    /// con otros roles (administrador, supervisor, inspector...), porque el correo es su usuario de acceso.
    ///
    /// Correos compartidos: un correo notifica a una sola persona. Al asignarlo a alguien, se quita de las
    /// demás fichas que lo tenían (dejan de recibir avisos) y su cuenta pasa a la nueva persona.
    /// </summary>
    [HttpPost("personal/{id:long}/asegurar-acceso")]
    public async Task<IActionResult> AsegurarAcceso(long id, [FromBody] JsonElement cuerpo,
        [FromServices] ILogger<PersonalController> log, [FromServices] IEnvioCorreo envio,
        [FromServices] IOptions<OpcionesCorreo> opcionesCorreo, [FromServices] IOptions<OpcionesNotificaciones> opcionesAvisos,
        [FromServices] IOptions<Services.Directorio.OpcionesDirectorio> opcionesDirectorio, CancellationToken ct)
    {
        var gestiona = User.TienePermiso("personal.update");
        if (!gestiona && !User.TienePermiso("inspecciones.create") && !User.TienePermiso("inspecciones.update"))
            return DenegarGestionDeCuentas();

        var (e, errores) = Leer(cuerpo);
        var correo = e.Texto("correo_empresa", requerido: true, max: 250)?.Trim().ToLowerInvariant();
        if (correo is not null && !EsCorreo(correo)) e.Error("correo_empresa", "El campo correo_empresa debe ser una dirección de correo válida.");
        // Quien edita inspecciones puede registrar correos de cualquier dominio.
        var dominio = opcionesDirectorio.Value.DominioCorporativo;
        var forzar = e.Booleano("forzar_reasignacion") ?? false;
        if (errores.Count > 0)
            return UnprocessableEntity(new { success = false, message = errores.First().Value[0], errors = Limpios(errores) });

        var personal = await Db.Personal.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (personal is null) return NoEncontrado("Personal no encontrado");

        // Sin personal.update no se tocan cuentas con roles de trabajo (administrador, supervisor, inspector).
        if (!gestiona)
        {
            var existente = await Db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
                .FirstOrDefaultAsync(u => u.Email == correo, ct);
            var delPersonal = await Db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
                .FirstOrDefaultAsync(u => u.PersonalId == personal.Id && u.Activo, ct);
            var mismo = existente is not null && existente.PersonalId == personal.Id;
            if (!mismo && (EsCuentaProtegida(existente) || EsCuentaProtegida(delPersonal)))
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    message = "Ese correo es el usuario de acceso de una cuenta del sistema (administrador, supervisor o inspector). Pide a un administrador que lo cambie.",
                    error_code = "CUENTA_PROTEGIDA",
                });
        }

        var correoAnterior = personal.CorreoEmpresa;
        ResultadoVinculo r;
        try
        {
            r = await CuentasUsuario.VincularAsync(Db, personal, correo!, forzar, dominio, ct);
        }
        catch (ConflictoCorreo c)
        {
            return Conflict(new
            {
                success = false,
                message = "El correo ya es el usuario de otra persona vigente. Si quien lo usa dejó el puesto, al reasignarlo su usuario queda inactivo con su historial y se crea uno nuevo para esta persona.",
                error_code = "CORREO_EN_USO",
                data = new
                {
                    usuario_existente = new
                    {
                        id = c.Existente.Id, name = c.Existente.Name, email = c.Existente.Email,
                        personal_actual = c.PersonaActual ?? "Sin personal vinculado", personal_actual_id = c.Existente.PersonalId,
                    },
                    personal_nuevo = new { id = personal.Id, name = personal.Name },
                },
            });
        }

        Registrar(log, personal.Id, correoAnterior, correo!, r.CorreoLiberadoEn);
        var claveEnviada = r.ClaveTemporal is { } clave
            && await CuentasUsuario.EnviarClaveTemporalAsync(envio, opcionesCorreo.Value, r.Usuario, clave, opcionesAvisos.Value.FrontendUrl, log, ct);
        var mensaje = r.Accion switch
        {
            "ya_vinculado" => "El personal ya tiene usuario vinculado",
            "usuario_vinculado" => "Usuario vinculado exitosamente al personal",
            "reasignado" => "Correo reasignado: el usuario anterior quedó inactivo con su historial",
            "correo_actualizado" => "Correo actualizado en personal y usuario",
            _ => "Usuario creado exitosamente",
        };
        if (r.ClaveTemporal is not null)
            mensaje += claveEnviada ? ". Se envió una contraseña temporal a su correo." : ". No se pudo enviar la contraseña temporal: usa «Reenviar contraseña temporal» en su ficha de Personal.";
        await Db.Entry(r.Usuario).Collection(u => u.UserRoles).Query().Include(ur => ur.Role).LoadAsync(ct);
        return Ok(new
        {
            success = true,
            message = mensaje,
            data = new
            {
                personal = PersonalDto.Desde(personal), usuario = UsuarioCuenta.De(r.Usuario, conRoles: r.Accion is "usuario_creado" or "usuario_vinculado"),
                accion = r.Accion, correo_liberado_en = r.CorreoLiberadoEn, clave_temporal_enviada = claveEnviada,
                pendientes_anterior = r.Anterior?.PersonalId is { } pa ? PendientesPersonal.Json(await PendientesPersonal.ResumenAsync(Db, pa, ct)) : null,
            },
        });
    }

    /// <summary>Cuenta activa con algún rol distinto de Personal.</summary>
    private static bool EsCuentaProtegida(User? cuenta) =>
        cuenta is not null && cuenta.UserRoles.Any(r => r.Role is not null
            && !string.Equals(r.Role.Name, "Personal", StringComparison.OrdinalIgnoreCase));

    private void Registrar(ILogger log, long personalId, string? anterior, string nuevo, List<long> liberadas)
    {
        if (string.Equals(anterior, nuevo, StringComparison.OrdinalIgnoreCase) && liberadas.Count == 0) return;
        log.LogInformation(
            "Usuario {UserId} cambió el correo del personal {PersonalId}: {Anterior} → {Nuevo}. Se quitó de: {Liberadas}",
            User.UserId(), personalId, anterior ?? "(vacío)", nuevo, liberadas.Count == 0 ? "-" : string.Join(", ", liberadas));
    }

    private static bool EsCorreo(string valor) =>
        System.Net.Mail.MailAddress.TryCreate(valor, out var m) && m.Address == valor && valor.Contains('.', StringComparison.Ordinal);

    /// <summary>Clave que nadie conoce: estas cuentas entran con Microsoft o tras un cambio de clave.</summary>
    private static string ClaveAleatoria() => CuentasInspector.ClaveAleatoria();

    private string DominioCorporativo => HttpContext.RequestServices
        .GetRequiredService<IOptions<Services.Directorio.OpcionesDirectorio>>().Value.DominioCorporativo;
}

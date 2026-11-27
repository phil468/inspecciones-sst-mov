using System.Security.Cryptography;
using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>Usuario en las respuestas de personal (sin contraseña). Roles solo cuando Laravel los cargaba.</summary>
public record UsuarioCuenta(long Id, long? PersonalId, string Name, string Email, string? MicrosoftId, string? Avatar,
    bool Activo, DateTime? EmailVerifiedAt, DateTime? CreatedAt, DateTime? UpdatedAt)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<RolSimple>? Roles { get; init; }

    public static UsuarioCuenta De(User u, bool conRoles = false) =>
        new(u.Id, u.PersonalId, u.Name, u.Email, u.MicrosoftId, u.Avatar, u.Activo, u.EmailVerifiedAt, u.CreatedAt, u.UpdatedAt)
        {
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
            var correo = e.Texto("correo_empresa", requerido: inspector is true, max: 250);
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
        if (inspector is not null) personal.Inspector = inspector.Value;

        // Al inspector se le vincula la cuenta de su correo: si esa cuenta ya es de otra persona,
        // se quedaría sin cuenta propia sin que nadie lo note.
        if (personal.Inspector && !string.IsNullOrEmpty(personal.CorreoEmpresa) && !errores.ContainsKey("correo_empresa"))
        {
            var otra = await Db.Users.Where(u => u.Email == personal.CorreoEmpresa && u.PersonalId != null && u.PersonalId != personal.Id)
                .Select(u => new { u.Personal!.Name, u.Personal.Nombres, u.Personal.ApellidoPaterno, u.Personal.Dni })
                .FirstOrDefaultAsync(ct);
            if (otra is not null)
            {
                var quien = !string.IsNullOrWhiteSpace(otra.Name) ? otra.Name
                    : $"{otra.Nombres} {otra.ApellidoPaterno}".Trim() is { Length: > 0 } n ? n : $"DNI {otra.Dni}";
                e.Error("correo_empresa", $"El correo ya pertenece a la cuenta de {quien}. Usa otro correo para este inspector.");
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

        string? accion = null;
        if (personal.Inspector && !string.IsNullOrEmpty(personal.CorreoEmpresa))
            accion = await AsegurarCuentaDeInspectorAsync(personal, ct);

        var data = await ConRelaciones(conJefe: false).FirstAsync(x => x.Id == personal.Id, ct);
        var cuerpoRespuesta = new
        {
            success = true,
            message = nuevo ? "Personal creado exitosamente" : "Personal actualizado exitosamente",
            usuario_accion = accion,
            data = Catalogo.Personal(data, conJefe: false),
        };
        return nuevo ? StatusCode(StatusCodes.Status201Created, cuerpoRespuesta) : Ok(cuerpoRespuesta);
    }

    /// <summary>
    /// Un inspector necesita una cuenta para firmar y aprobar: se crea con rol Operador, o se le da
    /// ese rol a la existente salvo que sea Administrador o Supervisor.
    /// </summary>
    private async Task<string> AsegurarCuentaDeInspectorAsync(Personal personal, CancellationToken ct)
    {
        var operador = await Db.Roles.FirstOrDefaultAsync(r => r.Name == "Operador", ct);
        var usuario = await Db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
            .FirstOrDefaultAsync(u => u.Email == personal.CorreoEmpresa, ct);
        string accion;

        if (usuario is null)
        {
            usuario = new User
            {
                Name = personal.Name ?? string.Empty, Email = personal.CorreoEmpresa!, Activo = true,
                PersonalId = personal.Id, Password = ClaveAleatoria(),
            };
            if (operador is not null) usuario.UserRoles.Add(new UserRole { RoleId = operador.Id });
            Db.Users.Add(usuario);
            accion = "usuario_creado";
        }
        else
        {
            var roles = usuario.UserRoles.Select(r => r.Role?.Name).ToList();
            if (roles.Contains("Administrador") || roles.Contains("Supervisor")) accion = "sin_cambios_por_rol_superior";
            else if (roles.Contains("Personal") && operador is not null)
            {
                usuario.UserRoles.Clear();
                usuario.UserRoles.Add(new UserRole { RoleId = operador.Id });
                accion = "rol_actualizado_a_operador";
            }
            else if (usuario.UserRoles.Count == 0 && operador is not null)
            {
                usuario.UserRoles.Add(new UserRole { RoleId = operador.Id });
                accion = "rol_asignado_operador";
            }
            else accion = "sin_cambios";

            usuario.PersonalId ??= personal.Id;
        }
        await Db.SaveChangesAsync(ct);
        return accion;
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
        return Ok(new { success = true, message = "Personal marcado como cesado", data = PersonalDto.Desde(personal) });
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
        [FromServices] ILogger<PersonalController> log, CancellationToken ct)
    {
        var gestiona = User.TienePermiso("personal.update");
        if (!gestiona && !User.TienePermiso("inspecciones.create") && !User.TienePermiso("inspecciones.update"))
            return DenegarGestionDeCuentas();

        var (e, errores) = Leer(cuerpo);
        var correo = e.Texto("correo_empresa", requerido: true, max: 250)?.Trim();
        if (correo is not null && !EsCorreo(correo)) e.Error("correo_empresa", "El campo correo_empresa debe ser una dirección de correo válida.");
        var forzar = e.Booleano("forzar_reasignacion") ?? false;
        if (errores.Count > 0)
            return UnprocessableEntity(new { success = false, message = "Correo inválido", errors = Limpios(errores) });

        var personal = await Db.Personal.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (personal is null) return NoEncontrado("Personal no encontrado");

        var existente = await Db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
            .FirstOrDefaultAsync(u => u.Email == correo, ct);
        var delPersonal = await Db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
            .FirstOrDefaultAsync(u => u.PersonalId == personal.Id && u.Activo, ct);
        var correoAnterior = personal.CorreoEmpresa;

        if (existente is not null && existente.PersonalId == personal.Id)
        {
            var liberadas = await LiberarCorreoCompartidoAsync(correo!, personal.Id, ct);
            personal.CorreoEmpresa = correo;
            await Db.SaveChangesAsync(ct);
            return Ok(new
            {
                success = true,
                message = "El personal ya tiene usuario vinculado",
                data = new { personal = PersonalDto.Desde(personal), usuario = UsuarioCuenta.De(existente), accion = "ya_vinculado", correo_liberado_en = liberadas },
            });
        }

        // Sin personal.update no se tocan cuentas con roles de trabajo.
        if (!gestiona && (EsCuentaProtegida(existente) || EsCuentaProtegida(delPersonal)))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                message = "Ese correo es el usuario de acceso de una cuenta del sistema (administrador, supervisor o inspector). Pide a un administrador que lo cambie.",
                error_code = "CUENTA_PROTEGIDA",
            });

        if (existente is not null)
        {
            if (existente.PersonalId is { } otroId && !forzar)
            {
                var otro = await Db.Personal.AsNoTracking().Where(p => p.Id == otroId).Select(p => p.Name).FirstOrDefaultAsync(ct);
                return Conflict(new
                {
                    success = false,
                    message = "El correo ya está asignado a otra persona. Si es un correo compartido, al reasignarlo esa persona dejará de recibir los avisos.",
                    error_code = "CORREO_EN_USO",
                    data = new
                    {
                        usuario_existente = new
                        {
                            id = existente.Id, name = existente.Name, email = existente.Email,
                            personal_actual = otro ?? "Sin personal vinculado", personal_actual_id = otroId,
                        },
                        personal_nuevo = new { id = personal.Id, name = personal.Name },
                    },
                });
            }

            var libre = existente.PersonalId is null;
            // La cuenta propia anterior (rol Personal) queda inactiva: su acceso pasa a ser el correo compartido.
            if (delPersonal is not null && delPersonal.Id != existente.Id)
            {
                delPersonal.PersonalId = null;
                delPersonal.Activo = false;
            }
            existente.PersonalId = personal.Id;
            existente.Name = personal.Name ?? existente.Name;
            existente.Activo = true;
            var liberadas = await LiberarCorreoCompartidoAsync(correo!, personal.Id, ct);
            personal.CorreoEmpresa = correo;
            await Db.SaveChangesAsync(ct);
            Registrar(log, personal.Id, correoAnterior, correo!, liberadas);
            return Ok(new
            {
                success = true,
                message = libre ? "Usuario vinculado exitosamente al personal" : "Correo reasignado: la otra persona dejó de recibir los avisos de este correo",
                data = new
                {
                    personal = PersonalDto.Desde(personal), usuario = UsuarioCuenta.De(existente, conRoles: libre),
                    accion = libre ? "usuario_vinculado" : "reasignado", correo_liberado_en = liberadas,
                },
            });
        }

        if (delPersonal is not null)
        {
            delPersonal.Email = correo!;
            var liberadas = await LiberarCorreoCompartidoAsync(correo!, personal.Id, ct);
            personal.CorreoEmpresa = correo;
            await Db.SaveChangesAsync(ct);
            Registrar(log, personal.Id, correoAnterior, correo!, liberadas);
            return Ok(new
            {
                success = true,
                message = "Correo actualizado en personal y usuario",
                data = new { personal = PersonalDto.Desde(personal), usuario = UsuarioCuenta.De(delPersonal), accion = "correo_actualizado", correo_liberado_en = liberadas },
            });
        }

        var liberadasNuevo = await LiberarCorreoCompartidoAsync(correo!, personal.Id, ct);
        personal.CorreoEmpresa = correo;
        var nuevo = new User
        {
            Name = personal.Name ?? string.Empty, Email = correo!, Password = ClaveAleatoria(), PersonalId = personal.Id, Activo = true,
        };
        var rolPersonal = await Db.Roles.FirstOrDefaultAsync(r => r.Name == "Personal", ct);
        if (rolPersonal is not null) nuevo.UserRoles.Add(new UserRole { RoleId = rolPersonal.Id, Role = rolPersonal });
        Db.Users.Add(nuevo);
        await Db.SaveChangesAsync(ct);
        Registrar(log, personal.Id, correoAnterior, correo!, liberadasNuevo);
        return Ok(new
        {
            success = true,
            message = "Usuario creado exitosamente con rol Personal",
            data = new { personal = PersonalDto.Desde(personal), usuario = UsuarioCuenta.De(nuevo, conRoles: true), accion = "usuario_creado", correo_liberado_en = liberadasNuevo },
        });
    }

    /// <summary>Cuenta activa con algún rol distinto de Personal.</summary>
    private static bool EsCuentaProtegida(User? cuenta) =>
        cuenta is not null && cuenta.UserRoles.Any(r => r.Role is not null
            && !string.Equals(r.Role.Name, "Personal", StringComparison.OrdinalIgnoreCase));

    /// <summary>Quita el correo de las demás fichas que lo compartían. Devuelve sus id.</summary>
    private async Task<List<long>> LiberarCorreoCompartidoAsync(string correo, long personalId, CancellationToken ct)
    {
        var otras = await Db.Personal.Where(p => p.Id != personalId && p.CorreoEmpresa == correo).ToListAsync(ct);
        foreach (var p in otras) p.CorreoEmpresa = null;
        return otras.Select(p => p.Id).ToList();
    }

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
    private static string ClaveAleatoria() => BCrypt.Net.BCrypt.HashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)), 12);
}

using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Directorio;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>
/// Directorio de personal de la empresa (base general del .31), para buscar a una persona por DNI o
/// nombre y llenar formularios. Tiene DNI y correos: solo para quien registra personal o inspecciones
/// (el mismo criterio que los datos personales del catálogo).
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/directorio")]
[RequierePermiso("personal.view", "personal.create", "personal.update", "inspecciones.create", "inspecciones.update")]
public class DirectorioController(DirectorioPersonal directorio, AppDbContext db, CatalogosDelDirectorio catalogos,
    ILogger<DirectorioController> log) : ControllerBase
{
    /// <summary>Persona en las respuestas (snake_case, como el resto de la API).</summary>
    public record PersonaDirectorio(
        string? codigo, string documento, string? apellido_paterno, string? apellido_materno, string? nombres,
        string? puesto, string? sede, string? area, string? correo, string? correo_personal)
    {
        public static PersonaDirectorio De(FilaDirectorio f) => new(f.Codigo, f.Documento, f.ApellidoPaterno,
            f.ApellidoMaterno, f.Nombres, f.Puesto, f.Sede, f.Area, f.Correo, f.CorreoPersonal);
    }

    /// <summary>Busca entre el personal vigente: GET /api/v1/directorio/personal?q=perez juan&amp;limite=20</summary>
    [HttpGet("personal")]
    public async Task<IActionResult> Buscar([FromQuery] string? q, [FromQuery] int limite = 20, CancellationToken ct = default)
    {
        if (TextoBusqueda.Normalizar(q).Length < 2)
            return Ok(new { success = true, data = Array.Empty<PersonaDirectorio>() });
        var datos = await Leer(ct);
        if (datos is null) return NoDisponible();
        var data = DirectorioPersonal.Buscar(datos, q, limite).Select(PersonaDirectorio.De).ToList();
        return Ok(new { success = true, data, version = datos.Version });
    }

    /// <summary>
    /// Todo el personal vigente y los documentos cesados recientes, para usar sin conexión.
    /// Con If-None-Match igual a la versión que ya tiene el dispositivo responde 304 (sin datos).
    /// </summary>
    [HttpGet("personal/paquete")]
    public async Task<IActionResult> Paquete(CancellationToken ct)
    {
        var datos = await Leer(ct);
        if (datos is null) return NoDisponible();
        var etiqueta = $"\"{datos.Version}\"";
        Response.Headers.CacheControl = "private, no-cache";
        Response.Headers.ETag = etiqueta;
        if (Request.Headers.IfNoneMatch.Any(v => v == etiqueta || v == datos.Version))
            return StatusCode(StatusCodes.Status304NotModified);
        return Ok(new
        {
            success = true,
            version = datos.Version,
            generado_en = datos.LeidaEn,
            personal = datos.Vigentes.Select(PersonaDirectorio.De),
            cesados = datos.Cesados.Select(f => f.Documento),
        });
    }

    /// <summary>
    /// Sede, cargo (puesto) y área del directorio frente a los catálogos de la app. Con "crear": false
    /// solo informa qué falta, para pedir confirmación; con "crear": true crea lo que falta y reactiva
    /// lo desactivado. Desde Nuevo Personal, cada dato necesita el permiso de crear de su catálogo
    /// (fundos.create, cargos.create, areas.create).
    /// POST /api/v1/directorio/catalogos { empresa_id, sede, puesto, area, crear }
    /// </summary>
    [HttpPost("catalogos")]
    [RequierePermiso("personal.create", "personal.update")]
    public async Task<IActionResult> Catalogos([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var e = new Entrada(cuerpo, "", errores);
        var empresaId = e.Entero("empresa_id");
        var sede = e.Texto("sede", max: 255);
        var puesto = e.Texto("puesto", max: 100);
        var area = e.Texto("area", max: 250);
        var crear = e.Booleano("crear") ?? false;
        if (empresaId is { } emp && !await db.Empresas.AnyAsync(x => x.Id == emp, ct))
            e.Error("empresa_id", "La empresa seleccionada no existe.");
        if (errores.Count > 0) return Invalido(errores);

        var r = await catalogos.ResolverAsync(empresaId, sede, puesto, area, crear, User.TienePermiso, ct);
        return Ok(new { success = true, data = r });
    }

    /// <summary>
    /// Registra en la app a una persona del directorio para elegirla en una inspección (responsable,
    /// visor o responsable de levantamiento). Lo puede hacer quien registra personal o quien crea o
    /// edita inspecciones, pero solo con los datos del directorio: nombre, DNI, correo corporativo,
    /// cargo y área (que se crean si no existen) y su sede (que se crea en el catálogo).
    /// Si la persona ya está registrada (mismo DNI), la devuelve sin cambiarla.
    /// POST /api/v1/directorio/registrar { documento, empresa_id? }
    /// </summary>
    [HttpPost("registrar")]
    [RequierePermiso("personal.create", "inspecciones.create", "inspecciones.update")]
    public async Task<IActionResult> Registrar([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var e = new Entrada(cuerpo, "", errores);
        var documento = e.Texto("documento", requerido: true, max: 30);
        var empresaId = e.Entero("empresa_id");
        if (errores.Count > 0) return Invalido(errores);

        var datos = await Leer(ct);
        if (datos is null) return NoDisponible();
        var clave = TextoBusqueda.ClaveDocumento(documento);
        var fila = datos.Vigentes.FirstOrDefault(f => TextoBusqueda.ClaveDocumento(f.Documento) == clave);
        if (fila is null)
            return NotFound(new { success = false, message = "La persona no está en el directorio o ya no está vigente." });

        // ¿Ya está registrada? (también si se borró: el DNI es único en la tabla)
        var existente = await BuscarPorDocumentoAsync(clave, ct);
        if (existente is not null && existente.DeletedAt is null)
            return Ok(new { success = true, data = new { estado = "existente", personal = await PersonalDtoAsync(existente.Id, ct), catalogos = (object?)null } });

        if (empresaId is { } emp)
        {
            if (!await db.Empresas.AnyAsync(x => x.Id == emp, ct)) e.Error("empresa_id", "La empresa seleccionada no existe.");
        }
        else
        {
            var activas = await db.Empresas.Where(x => x.Activo).Select(x => x.Id).Take(2).ToListAsync(ct);
            if (activas.Count == 1) empresaId = activas[0];
            else e.Error("empresa_id", "Elige la empresa de la inspección.");
        }
        if (errores.Count > 0) return Invalido(errores);

        // Quien arma inspecciones también puede crear la sede, el cargo y el área de esta persona.
        var r = await catalogos.ResolverAsync(empresaId, fila.Sede, fila.Puesto, fila.Area, crear: true, _ => true, ct);

        var personal = existente ?? new Personal();
        personal.DeletedAt = null;
        personal.Dni = fila.Documento;
        personal.Nombres = fila.Nombres;
        personal.ApellidoPaterno = fila.ApellidoPaterno;
        personal.ApellidoMaterno = fila.ApellidoMaterno;
        personal.Name = string.Join(' ', new[] { fila.Nombres, fila.ApellidoPaterno, fila.ApellidoMaterno }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        personal.EmpresaId = empresaId;
        personal.CargoId = r.cargo?.id ?? personal.CargoId;
        personal.AreaId = r.area?.id ?? personal.AreaId;
        personal.CorreoEmpresa ??= fila.Correo;
        personal.Estado = 1;
        personal.Cesado = 0;
        personal.FechaCese = null;
        if (existente is null) db.Personal.Add(personal);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Otro dispositivo lo registró al mismo tiempo: se devuelve ese registro.
            db.Entry(personal).State = EntityState.Detached;
            var ganador = await BuscarPorDocumentoAsync(clave, ct);
            if (ganador is null) throw;
            return Ok(new { success = true, data = new { estado = "existente", personal = await PersonalDtoAsync(ganador.Id, ct), catalogos = (object?)null } });
        }

        log.LogInformation("Personal {PersonalId} (documento {Documento}) registrado desde el directorio por el usuario {Usuario}",
            personal.Id, personal.Dni, User.Identity?.Name);
        return StatusCode(StatusCodes.Status201Created, new
        {
            success = true,
            data = new { estado = existente is null ? "creado" : "restaurado", personal = await PersonalDtoAsync(personal.Id, ct), catalogos = r },
        });
    }

    private async Task<Personal?> BuscarPorDocumentoAsync(string clave, CancellationToken ct)
    {
        if (clave.Length == 0) return null;
        var candidatos = await db.Personal.IgnoreQueryFilters().Where(p => p.Dni != null && p.Dni.EndsWith(clave)).ToListAsync(ct);
        return candidatos.Where(p => TextoBusqueda.ClaveDocumento(p.Dni) == clave)
            .OrderBy(p => p.DeletedAt != null).FirstOrDefault();
    }

    private async Task<object> PersonalDtoAsync(long id, CancellationToken ct)
    {
        var p = await db.Personal.AsNoTracking()
            .Include(x => x.Empresa).Include(x => x.Area).Include(x => x.Cargo)
            .Include(x => x.TipoDeTrabajador).Include(x => x.TipoDePersonal).Include(x => x.Planilla)
            .FirstAsync(x => x.Id == id, ct);
        return Catalogo.Personal(p, conJefe: false);
    }

    private UnprocessableEntityObjectResult Invalido(Dictionary<string, string[]> errores) =>
        UnprocessableEntity(new { success = false, errors = errores.ToDictionary(x => x.Key.TrimStart('.'), x => x.Value) });

    private async Task<DirectorioPersonal.Instantanea?> Leer(CancellationToken ct)
    {
        if (!directorio.Configurado) return null;
        try { return await directorio.ObtenerAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No se pudo leer el directorio de personal");
            return null;
        }
    }

    private ObjectResult NoDisponible() => StatusCode(StatusCodes.Status503ServiceUnavailable, new
    {
        success = false,
        message = "El directorio de personal no está disponible en este momento. Puedes escribir los datos a mano.",
    });
}

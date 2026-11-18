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
public class DirectorioController(DirectorioPersonal directorio, AppDbContext db, ILogger<DirectorioController> log) : ControllerBase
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

    /// <summary>Resultado de buscar (o crear) un dato del catálogo a partir del directorio.</summary>
    /// <param name="estado">
    /// existe | inactivo (existe, desactivado) | falta | creado | reactivado | sin_permiso |
    /// sin_empresa (área sin empresa elegida: las áreas son de una empresa)
    /// </param>
    public record DatoDeCatalogo(string nombre, string estado, long? id, object? item);

    /// <summary>
    /// Sede, cargo (puesto) y área del directorio frente a los catálogos de la app, comparando nombres
    /// sin tildes ni mayúsculas (así no se duplican aunque el dispositivo tenga catálogos viejos).
    /// Con "crear": false solo informa qué falta, para pedir confirmación; con "crear": true crea lo
    /// que falta y reactiva lo desactivado. Cada dato necesita el permiso de crear de su catálogo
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
        var sede = Limpio(e.Texto("sede", max: 255));
        var puesto = Limpio(e.Texto("puesto", max: 100));
        var area = Limpio(e.Texto("area", max: 250));
        var crear = e.Booleano("crear") ?? false;
        if (empresaId is { } emp && !await db.Empresas.AnyAsync(x => x.Id == emp, ct))
            e.Error("empresa_id", "La empresa seleccionada no existe.");
        if (errores.Count > 0)
            return UnprocessableEntity(new { success = false, errors = errores.ToDictionary(x => x.Key.TrimStart('.'), x => x.Value) });

        // Lo creado o reactivado recibe su id y sus datos después de guardar.
        var pendientes = new List<(Func<DatoDeCatalogo> Final, Action<DatoDeCatalogo> Asignar)>();
        DatoDeCatalogo? datoSede = null, datoCargo = null, datoArea = null;

        DatoDeCatalogo Resolver<T>(T? existente, bool activo, string nombre, string permiso, Func<T> nueva,
            Action<T> activar, Func<T, string> nombreDe, Func<T, object> item, Action<DatoDeCatalogo> asignar) where T : EntidadBase
        {
            if (existente is not null && activo) return new(nombreDe(existente), "existe", existente.Id, item(existente));
            if (!User.TienePermiso(permiso)) return new(existente is null ? nombre : nombreDe(existente), "sin_permiso", existente?.Id, null);
            if (!crear) return existente is null ? new(nombre, "falta", null, null) : new(nombreDe(existente), "inactivo", existente.Id, null);

            var entidad = existente ?? nueva();
            if (existente is null) db.Add(entidad);
            else activar(entidad);
            var estado = existente is null ? "creado" : "reactivado";
            pendientes.Add((() => new(nombreDe(entidad), estado, entidad.Id, item(entidad)), asignar));
            return new(nombreDe(entidad), estado, null, null);
        }

        if (sede is not null)
        {
            var f = (await db.Fundos.ToListAsync(ct)).Where(x => Igual(x.Nombre, sede))
                .OrderByDescending(x => x.Activo).FirstOrDefault();
            datoSede = Resolver(f, f?.Activo == true, sede, "fundos.create", () => new Fundo { Nombre = sede },
                x => x.Activo = true, x => x.Nombre, x => Catalogo.Fundo(x), d => datoSede = d);
        }

        if (puesto is not null)
        {
            var c = (await db.Cargos.ToListAsync(ct)).Where(x => Igual(x.Name, puesto))
                .OrderByDescending(x => x.Estado).FirstOrDefault();
            datoCargo = Resolver(c, c?.Estado == 1, puesto, "cargos.create",
                () => new Cargo { Name = puesto, EmpresaId = empresaId, Estado = 1 },
                x => x.Estado = 1, x => x.Name ?? puesto, x => Catalogo.Cargo(x), d => datoCargo = d);
        }

        if (area is not null)
        {
            if (empresaId is not { } idEmpresa) datoArea = new(area, "sin_empresa", null, null);
            else
            {
                var a = (await db.Areas.Where(x => x.EmpresaId == idEmpresa).ToListAsync(ct))
                    .Where(x => Igual(x.Name, area)).OrderByDescending(x => x.Activo).FirstOrDefault();
                var empresa = await db.Empresas.Where(x => x.Id == idEmpresa).Select(x => new IdNombre(x.Id, x.Name)).FirstAsync(ct);
                datoArea = Resolver(a, a?.Activo == true, area, "areas.create",
                    () => new Area { Name = area, EmpresaId = idEmpresa },
                    x => x.Activo = true, x => x.Name, x => Catalogo.Area(x, empresa), d => datoArea = d);
            }
        }

        if (pendientes.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            foreach (var (final, asignar) in pendientes) asignar(final());
        }

        return Ok(new { success = true, data = new { sede = datoSede, cargo = datoCargo, area = datoArea } });
    }

    private static string? Limpio(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ? null : string.Join(' ', texto.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static bool Igual(string? a, string b) =>
        a is not null && TextoBusqueda.Normalizar(a) == TextoBusqueda.Normalizar(b);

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

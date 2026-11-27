using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Services;
using Insst.Api.Services.Directorio;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Insst.Api.Controllers;

/// <summary>
/// Botón "Actualizar desde el directorio" de las listas de sedes y áreas: crea las que usa el personal
/// vigente del .31 y aún no están en el catálogo. Cada catálogo exige su permiso de creación.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/directorio/importar-catalogos")]
[RequierePermiso("fundos.create", "areas.create")]
public class ImportacionCatalogosController(DirectorioPersonal directorio, ImportacionCatalogos importacion,
    ILogger<ImportacionCatalogosController> log) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Importar([FromBody] JsonElement? cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var e = new Entrada(cuerpo ?? default, "", errores);
        var empresaId = cuerpo is { ValueKind: JsonValueKind.Object } ? e.Entero("empresa_id") : null;
        var quiere = cuerpo is { ValueKind: JsonValueKind.Object } ? e.Texto("catalogo") : null; // sedes | areas | null (ambos)
        if (errores.Count > 0) return UnprocessableEntity(new { success = false, errors = errores });

        var sedes = quiere is null or "sedes" && User.TienePermiso("fundos.create");
        var areas = quiere is null or "areas" && User.TienePermiso("areas.create");
        if (!sedes && !areas)
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "No tienes permiso para crear ese catálogo" });

        if (!directorio.Configurado)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false, message = "El directorio de personal no está configurado." });
        try
        {
            var r = await importacion.ImportarAsync(empresaId, sedes, areas, ct, manual: true);
            log.LogInformation("Usuario {UserId} importó del directorio {Sedes} sede(s) y {Areas} área(s)",
                User.UserId(), r.SedesCreadas.Count, r.AreasCreadas.Count);
            var partes = new List<string>();
            if (sedes) partes.Add(r.SedesCreadas.Count == 0 ? "no hay sedes nuevas" : $"{r.SedesCreadas.Count} sede(s) nueva(s)");
            if (areas && r.Aviso is null) partes.Add(r.AreasCreadas.Count == 0 ? "no hay áreas nuevas" : $"{r.AreasCreadas.Count} área(s) nueva(s)");
            var mensaje = char.ToUpper(string.Join(" y ", partes)[0]) + string.Join(" y ", partes)[1..] + ".";
            if (r.Aviso is not null) mensaje += " " + r.Aviso;
            return Ok(new
            {
                success = true,
                message = mensaje,
                data = new
                {
                    sedes_en_directorio = r.SedesEnDirectorio, sedes_creadas = r.SedesCreadas,
                    areas_en_directorio = r.AreasEnDirectorio, areas_creadas = r.AreasCreadas, aviso = r.Aviso,
                },
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No se pudo importar sedes y áreas del directorio");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false, message = "No se pudo leer el directorio de personal. Intenta más tarde." });
        }
    }
}

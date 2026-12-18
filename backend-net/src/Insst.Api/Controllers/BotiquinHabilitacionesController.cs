using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Directorio;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Controllers;

/// <summary>
/// Habilitar temporalmente a una persona para que inspeccione botiquines en el mes. Lo hace un
/// administrador o supervisor que además tenga botiquines.inspeccionar por su rol (quien solo está
/// habilitado no puede habilitar a otros). Dura como máximo hasta el último día del mes.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/botiquin-habilitaciones")]
public class BotiquinHabilitacionesController(AppDbContext db, DirectorioPersonal directorio, CatalogosDelDirectorio catalogos,
    IOptions<OpcionesDirectorio> opcionesDirectorio, ILogger<BotiquinHabilitacionesController> log) : ControllerBase
{
    private const string DirectorioNoDisponible =
        "El directorio de personal no está disponible en este momento. Inténtalo en unos minutos.";

    private DateOnly Hoy => EstadosHallazgo.HoyLima(HttpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System);

    private static bool EsGestor(ClaimsPrincipal u) =>
        (u.IsInRole(Privilegios.RolAdministrador) || u.IsInRole("Supervisor")) && u.TienePermiso("botiquines.inspeccionar");

    private ObjectResult Prohibido() => StatusCode(StatusCodes.Status403Forbidden, new
    {
        success = false,
        message = "Solo un administrador o supervisor con acceso a la inspección de botiquines puede habilitar personal.",
    });

    /// <summary>Lo que puede hacer el usuario actual: la app lo usa para mostrar el menú.</summary>
    [HttpGet("mias")]
    public async Task<IActionResult> Mias(CancellationToken ct)
    {
        var a = await HabilitacionesBotiquin.DeUsuarioAsync(db, User.UserId(), Hoy, ct);
        return Ok(new
        {
            success = true,
            data = new { activa = a is not null, hasta = a?.Hasta.ToString("yyyy-MM-dd"), todos = a?.Todos ?? false, puede_habilitar = EsGestor(User) },
        });
    }

    /// <summary>Habilitaciones vigentes.</summary>
    [HttpGet]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        if (!EsGestor(User)) return Prohibido();
        var hoy = Hoy;
        var data = await db.BotiquinHabilitaciones.AsNoTracking()
            .Where(h => h.RevocadaAt == null && h.Hasta >= hoy)
            .OrderBy(h => h.Personal!.ApellidoPaterno).ThenBy(h => h.PersonalId).ThenBy(h => h.Botiquin!.Codigo)
            .Select(h => new
            {
                h.Id,
                h.PersonalId,
                Persona = ((h.Personal!.Nombres ?? "") + " " + (h.Personal.ApellidoPaterno ?? "")).Trim(),
                h.BotiquinId,
                Codigo = h.Botiquin == null ? null : h.Botiquin.Codigo,
                Desde = h.Desde.ToString("yyyy-MM-dd"),
                Hasta = h.Hasta.ToString("yyyy-MM-dd"),
                HabilitadoPor = db.Users.Where(u => u.Id == h.HabilitadoPorUserId).Select(u => u.Name).FirstOrDefault(),
                TieneUsuario = db.Users.Any(u => u.PersonalId == h.PersonalId && u.Activo),
            }).ToListAsync(ct);
        return Ok(new { success = true, data });
    }

    /// <summary>Persona en la búsqueda: del personal de la app (con id) o del directorio de la empresa (con documento).</summary>
    public record PersonaParaHabilitar(long? id, string? documento, string persona, string? cargo, bool tiene_usuario, bool del_directorio);

    /// <summary>
    /// Busca personal vigente para habilitar: primero el registrado en la app y, debajo, el de toda la
    /// empresa (directorio del .31) que aún no está registrado. Del personal de la app no se envía DNI ni
    /// correo; del directorio se envía el documento, que es lo que identifica a la persona al habilitarla.
    /// </summary>
    [HttpGet("personas")]
    public async Task<IActionResult> Personas([FromQuery] string? buscar, CancellationToken ct)
    {
        if (!EsGestor(User)) return Prohibido();
        var palabras = (buscar ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5).ToList();
        if (palabras.Sum(p => p.Length) < 3) return Ok(new { success = true, data = Array.Empty<object>() });
        var q = db.Personal.AsNoTracking().Where(p => p.Cesado == 0 && p.Estado == 1);
        foreach (var palabra in palabras)
            q = q.Where(p => p.Nombres!.Contains(palabra) || p.ApellidoPaterno!.Contains(palabra)
                || p.ApellidoMaterno!.Contains(palabra) || p.Dni == palabra);
        var locales = await q.OrderBy(p => p.ApellidoPaterno).ThenBy(p => p.Nombres).Take(20)
            .Select(p => new
            {
                p.Id,
                Persona = ((p.Nombres ?? "") + " " + (p.ApellidoPaterno ?? "") + " " + (p.ApellidoMaterno ?? "")).Trim(),
                Cargo = p.Cargo == null ? null : p.Cargo.Name,
                TieneUsuario = db.Users.Any(u => u.PersonalId == p.Id && u.Activo),
            }).ToListAsync(ct);
        var data = locales.Select(p => new PersonaParaHabilitar(p.Id, null, p.Persona, p.Cargo, p.TieneUsuario, false)).ToList();

        var directorioNoDisponible = false;
        if (directorio.Configurado && data.Count < 20)
        {
            try
            {
                var datos = await directorio.ObtenerAsync(ct);
                var candidatos = DirectorioPersonal.Buscar(datos, buscar, 20).ToList();
                // Quien ya está vigente en la app sale con su ficha (y no se repite); quien fue cesado o
                // borrado sale del directorio y se restaura al habilitarlo. Se compara con y sin ceros a
                // la izquierda ("00469781" y "469781").
                var posibles = candidatos.SelectMany(f => new[] { f.Documento, TextoBusqueda.ClaveDocumento(f.Documento) })
                    .Where(d => d.Length > 0).Distinct().ToList();
                var registrados = posibles.Count == 0 ? [] : await db.Personal.AsNoTracking()
                    .Where(p => p.Dni != null && p.Cesado == 0 && p.Estado == 1 && posibles.Contains(p.Dni))
                    .Select(p => new
                    {
                        p.Id,
                        p.Dni,
                        Persona = ((p.Nombres ?? "") + " " + (p.ApellidoPaterno ?? "") + " " + (p.ApellidoMaterno ?? "")).Trim(),
                        Cargo = p.Cargo == null ? null : p.Cargo.Name,
                        TieneUsuario = db.Users.Any(u => u.PersonalId == p.Id && u.Activo),
                    }).ToListAsync(ct);
                var porClave = registrados.GroupBy(p => TextoBusqueda.ClaveDocumento(p.Dni)).ToDictionary(g => g.Key, g => g.First());
                var yaListados = data.Select(p => p.id).ToHashSet();
                foreach (var f in candidatos)
                {
                    if (data.Count >= 20) break;
                    if (porClave.TryGetValue(TextoBusqueda.ClaveDocumento(f.Documento), out var local))
                    {
                        if (yaListados.Add(local.Id)) data.Add(new PersonaParaHabilitar(local.Id, null, local.Persona, local.Cargo, local.TieneUsuario, false));
                        continue;
                    }
                    data.Add(new PersonaParaHabilitar(null, f.Documento,
                        string.Join(' ', new[] { f.Nombres, f.ApellidoPaterno, f.ApellidoMaterno }.Where(x => !string.IsNullOrWhiteSpace(x))),
                        f.Puesto, false, true));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudo leer el directorio de personal para habilitar botiquines");
                directorioNoDisponible = true;
            }
        }
        return Ok(new { success = true, data, directorio_no_disponible = directorioNoDisponible });
    }

    /// <summary>personal_id, hasta (AAAA-MM-DD, por defecto fin de mes) y botiquin_ids (vacío = todos).</summary>
    [HttpPost]
    public async Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        if (!EsGestor(User)) return Prohibido();
        var errores = new Dictionary<string, string[]>();
        var e = new Entrada(cuerpo, "", errores);
        var hoy = Hoy;
        var finDeMes = new DateOnly(hoy.Year, hoy.Month, DateTime.DaysInMonth(hoy.Year, hoy.Month));

        // personal_id (ya está en la app) o documento (persona del directorio que se registra al habilitarla).
        var personalId = e.Entero("personal_id");
        var documento = personalId is null ? e.Texto("documento", max: 30) : null;
        FilaDirectorio? delDirectorio = null;
        if (personalId is { } pid)
        {
            if (!await db.Personal.AnyAsync(p => p.Id == pid && p.Cesado == 0, ct))
                e.Error("personal_id", "La persona no existe o está cesada.");
        }
        else if (documento is null)
            e.Error("personal_id", "Elige a la persona.");
        else
        {
            if (!directorio.Configurado)
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false, message = DirectorioNoDisponible });
            try
            {
                var clave = TextoBusqueda.ClaveDocumento(documento);
                delDirectorio = (await directorio.ObtenerAsync(ct)).Vigentes
                    .FirstOrDefault(f => clave.Length > 0 && TextoBusqueda.ClaveDocumento(f.Documento) == clave);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "No se pudo leer el directorio de personal para habilitar botiquines");
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false, message = DirectorioNoDisponible });
            }
            if (delDirectorio is null) e.Error("documento", "La persona no está en el directorio o ya no está vigente.");
        }

        var hasta = finDeMes;
        if (e.Texto("hasta") is { } texto)
        {
            if (!DateOnly.TryParseExact(texto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out hasta))
                e.Error("hasta", "La fecha no es válida.");
            else if (hasta < hoy || hasta > finDeMes)
                e.Error("hasta", $"La fecha debe estar entre hoy y el {finDeMes:dd/MM/yyyy} (fin de mes).");
        }

        var ids = new List<long?>();
        if (e.Tiene("botiquin_ids"))
        {
            var arreglo = cuerpo.GetProperty("botiquin_ids");
            // Nadie debe terminar con acceso a todos por un campo mal enviado.
            if (arreglo.ValueKind != JsonValueKind.Array) e.Error("botiquin_ids", "El campo botiquin_ids debe ser una lista.");
            else
                foreach (var x in arreglo.EnumerateArray())
                {
                    if (x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out var n)) ids.Add(n);
                    else e.Error("botiquin_ids", "Hay un botiquín no válido.");
                }
            ids = ids.Distinct().ToList();
            if (ids.Count > 0 && await db.Botiquines.CountAsync(b => ids.Contains(b.Id) && b.Activo, ct) != ids.Count)
                e.Error("botiquin_ids", "Algún botiquín no existe o está inactivo.");
        }
        if (errores.Count > 0)
            return UnprocessableEntity(new { success = false, errors = errores.ToDictionary(x => x.Key.TrimStart('.'), x => x.Value) });
        if (ids.Count == 0) ids.Add(null);

        if (delDirectorio is not null)
        {
            var nueva = await FichaDelDirectorio.RegistrarAsync(db, catalogos, opcionesDirectorio.Value, delDirectorio, ct);
            personalId = nueva.Id;
            log.LogInformation("Personal {PersonalId} registrado desde el directorio para habilitarlo en botiquines", nueva.Id);
        }

        // Si ya estaba habilitada para lo mismo, se cambia la fecha en vez de duplicar.
        var vigentes = await db.BotiquinHabilitaciones
            .Where(h => h.PersonalId == personalId && h.RevocadaAt == null && h.Hasta >= hoy).ToListAsync(ct);
        foreach (var id in ids)
        {
            if (vigentes.FirstOrDefault(h => h.BotiquinId == id) is { } h)
            {
                h.Hasta = hasta;
                h.HabilitadoPorUserId = User.UserId();
            }
            else
                db.BotiquinHabilitaciones.Add(new BotiquinHabilitacion
                {
                    PersonalId = personalId!.Value, BotiquinId = id, Desde = hoy, Hasta = hasta, HabilitadoPorUserId = User.UserId(),
                });
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Usuario {User} habilitó a la persona {Personal} para botiquines hasta {Hasta}", User.UserId(), personalId, hasta);

        var tieneUsuario = await db.Users.AnyAsync(u => u.PersonalId == personalId && u.Activo, ct);
        return StatusCode(StatusCodes.Status201Created, new
        {
            success = true,
            message = $"Persona habilitada hasta el {hasta:dd/MM/yyyy}"
                + (tieneUsuario ? "" : ", pero aún no tiene usuario: dale acceso desde Personal"),
            data = new { tiene_usuario = tieneUsuario, hasta = hasta.ToString("yyyy-MM-dd") },
        });
    }

    /// <summary>Quita la habilitación en el acto (queda registro de quién y cuándo).</summary>
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Quitar(long id, CancellationToken ct)
    {
        if (!EsGestor(User)) return Prohibido();
        var h = await db.BotiquinHabilitaciones.FirstOrDefaultAsync(x => x.Id == id && x.RevocadaAt == null, ct);
        if (h is null) return NotFound(new { success = false, message = "Habilitación no encontrada" });
        h.RevocadaAt = DateTime.UtcNow;
        h.RevocadaPorUserId = User.UserId();
        await db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Habilitación quitada" });
    }
}

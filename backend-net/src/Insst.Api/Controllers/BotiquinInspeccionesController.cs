using System.Globalization;
using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>
/// Inspección mensual de botiquines (SIG-FR-055). Una por botiquín y mes (mes de Lima); se
/// registra con sesión iniciada y queda cerrada. El sistema calcula la conformidad: es no conforme
/// si un insumo no llega al mínimo o está vencido. La foto es obligatoria.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/botiquin-inspecciones")]
public class BotiquinInspeccionesController(AppDbContext db, FotoStorage fotos, ILogger<BotiquinInspeccionesController> log)
    : ControllerBase
{
    private const string Inspeccionar = "botiquines.inspeccionar";

    /// <summary>Límite de quien está habilitado temporalmente; null si entra por permiso.</summary>
    private AlcanceBotiquines? Alcance => HabilitacionesBotiquin.Alcance(HttpContext);

    private TimeProvider Reloj => HttpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;

    /// <summary>Inspecciones de un mes (por defecto el actual) o de un botiquín.</summary>
    [HttpGet]
    [RequiereBotiquin("botiquines.view", Inspeccionar, "botiquines.validar")]
    public async Task<IActionResult> Lista([FromQuery] int? anio, [FromQuery] int? mes, [FromQuery] long? botiquinId,
        CancellationToken ct)
    {
        var q = db.BotiquinInspecciones.AsNoTracking().Include(i => i.Botiquin).ThenInclude(b => b!.Fundo).Include(i => i.Items).AsQueryable();
        if (Alcance is { Todos: false } alcance) q = q.Where(i => alcance.Ids.Contains(i.BotiquinId));
        if (botiquinId is { } b) q = q.Where(i => i.BotiquinId == b);
        else
        {
            var hoy = EstadosHallazgo.HoyLima(Reloj);
            var a = (short)(anio ?? hoy.Year);
            var m = (byte)(mes ?? hoy.Month);
            q = q.Where(i => i.Anio == a && i.Mes == m);
        }
        var lista = await q.OrderByDescending(i => i.Anio).ThenByDescending(i => i.Mes).ThenBy(i => i.Botiquin!.Codigo)
            .Take(500).ToListAsync(ct);
        return Ok(new { success = true, data = lista.Select(i => Resumen(i)) });
    }

    /// <summary>
    /// Formato SIG-FR-055 en Excel: tipo (fijo o portatil) o botiquinId, anio (por defecto el actual) y
    /// semestre (1 o 2; sin él, los dos).
    /// </summary>
    [HttpGet("excel")]
    [RequierePermiso("botiquines.view", Inspeccionar, "botiquines.validar")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(InspeccionesController.LimitePlantilla)]
    public async Task<IActionResult> Excel([FromQuery] string? tipo, [FromQuery] long? botiquinId, [FromQuery] int? anio,
        [FromQuery] int? semestre, [FromServices] ExcelBotiquines excel, CancellationToken ct)
    {
        if (botiquinId is { } b) tipo = await db.Botiquines.Where(x => x.Id == b).Select(x => x.Tipo).FirstOrDefaultAsync(ct);
        else if (tipo is null || !ValoresBotiquin.Tipos.Contains(tipo))
            return UnprocessableEntity(new { success = false, message = "El tipo debe ser fijo o portatil." });
        if (semestre is not (null or 1 or 2) || anio is < 2020 or > 2100)
            return UnprocessableEntity(new { success = false, message = "El año o el semestre no son válidos." });
        var archivo = tipo is null ? null
            : await excel.GenerarAsync(tipo, anio ?? EstadosHallazgo.HoyLima(Reloj).Year, semestre, botiquinId, ct);
        if (archivo is null) return NotFound(new { success = false, message = "No hay botiquines para el reporte" });
        return File(archivo.Value.Contenido, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", archivo.Value.Nombre);
    }

    [HttpGet("{id:long}")]
    [RequiereBotiquin("botiquines.view", Inspeccionar, "botiquines.validar")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var i = await db.BotiquinInspecciones.AsNoTracking()
            .Include(x => x.Botiquin).ThenInclude(b => b!.Fundo)
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null || Alcance?.Incluye(i.BotiquinId) == false)
            return NotFound(new { success = false, message = "Inspección no encontrada" });
        return Ok(new
        {
            success = true,
            data = new
            {
                resumen = Resumen(i),
                i.Observaciones,
                i.Foto,
                i.Latitud,
                i.Longitud,
                i.Firma,
                i.RevisadoAt,
                i.RevisionComentario,
                items = i.Items.OrderBy(x => x.Orden).Select(x => new
                {
                    x.Id, x.InsumoId, x.NombreInsumo, x.Presentacion, x.Unidad, x.Minimo, x.Cantidad,
                    FechaVencimiento = x.FechaVencimiento == null ? null : x.FechaVencimiento.Value.ToString("yyyy-MM-dd"), x.Cumple, x.Vencido,
                }),
            },
        });
    }

    /// <summary>
    /// Registra la inspección del mes. Cuerpo: local_id (UUID del dispositivo, evita duplicados al
    /// reintentar), botiquin_id, items [{insumo_id, cantidad, fecha_vencimiento (AAAA-MM-DD)}],
    /// foto (data URL), observaciones, latitud, longitud y firma (data URL), opcionales.
    /// Deben venir todos los insumos activos del tipo del botiquín.
    /// </summary>
    [HttpPost]
    [RequiereBotiquin(Inspeccionar)]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var e = new Entrada(cuerpo, "", errores);

        var localId = e.Texto("local_id", requerido: true, max: 36);
        if (localId is not null && !e.EsUuid(localId)) e.Error("local_id", "El local_id debe ser un UUID.");
        if (localId is not null && errores.Count == 0)
        {
            // Reintento de un envío que ya llegó: se devuelve lo guardado.
            var previa = await db.BotiquinInspecciones.AsNoTracking().Where(i => i.LocalId == localId)
                .Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
            if (previa is { } pid) return await Detalle(pid, ct);
        }

        var botiquinId = e.Entero("botiquin_id", requerido: true);
        var botiquin = botiquinId is null ? null
            : await db.Botiquines.Include(b => b.Fundo).FirstOrDefaultAsync(b => b.Id == botiquinId, ct);
        if (botiquinId is not null && botiquin is null) e.Error("botiquin_id", "El botiquín no existe.");
        else if (botiquin is not null && Alcance?.Incluye(botiquin.Id) == false)
            e.Error("botiquin_id", "No estás habilitado para inspeccionar este botiquín.");
        else if (botiquin is { Activo: false }) e.Error("botiquin_id", "El botiquín está inactivo.");

        var observaciones = e.Texto("observaciones", max: 1000)?.Trim();
        var foto = e.Texto("foto", requerido: true);
        if (foto is not null && !FotoStorage.EsBase64(foto)) e.Error("foto", "La foto debe ser una imagen.");
        var latitud = e.Decimal("latitud");
        var longitud = e.Decimal("longitud");
        if (latitud is < -90 or > 90) e.Error("latitud", "Latitud no válida.");
        if (longitud is < -180 or > 180) e.Error("longitud", "Longitud no válida.");
        var firma = e.Texto("firma");
        if (firma is not null && !firma.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            e.Error("firma", "La firma debe ser una imagen.");

        var ahora = Reloj.GetUtcNow().UtcDateTime;
        var hoy = EstadosHallazgo.HoyLima(Reloj);
        var anio = (short)hoy.Year;
        var mes = (byte)hoy.Month;

        var items = new List<BotiquinInspeccionItem>();
        if (botiquin is not null)
        {
            var insumos = await db.BotiquinInsumos.AsNoTracking()
                .Where(i => i.Tipo == botiquin.Tipo && i.Activo).OrderBy(i => i.Orden).ToListAsync(ct);
            var enviados = new Dictionary<long, Entrada>();
            foreach (var item in e.Lista("items") ?? [])
            {
                var insumoId = item.Entero("insumo_id", requerido: true);
                if (insumoId is { } iid) enviados[iid] = item;
            }
            foreach (var insumo in insumos)
            {
                if (!enviados.TryGetValue(insumo.Id, out var item))
                {
                    e.Error($"items.{insumo.Id}", $"Falta el conteo de «{insumo.Nombre}».");
                    continue;
                }
                var cantidad = item.Entero("cantidad", requerido: true);
                if (cantidad is < 0 or > 100_000) item.Error("cantidad", $"Cantidad no válida en «{insumo.Nombre}».");
                DateOnly? vence = null;
                var texto = item.Texto("fecha_vencimiento", max: 10);
                if (texto is not null)
                {
                    if (DateOnly.TryParseExact(texto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f))
                        vence = f;
                    else item.Error("fecha_vencimiento", $"Fecha de vencimiento no válida en «{insumo.Nombre}».");
                }
                if (insumo.ControlaVencimiento && cantidad > 0 && vence is null && texto is null)
                    item.Error("fecha_vencimiento", $"Indica el vencimiento de «{insumo.Nombre}».");
                if (!insumo.ControlaVencimiento) vence = null;

                var cant = (int)Math.Clamp(cantidad ?? 0, 0, 100_000);
                var vencido = vence is { } v && v < hoy;
                items.Add(new BotiquinInspeccionItem
                {
                    InsumoId = insumo.Id, NombreInsumo = insumo.Nombre, Presentacion = insumo.Presentacion,
                    Unidad = insumo.Unidad, Minimo = insumo.Minimo, Orden = insumo.Orden,
                    Cantidad = cant, FechaVencimiento = vence, Cumple = cant >= insumo.Minimo, Vencido = vencido,
                });
            }
            if (insumos.Count == 0) e.Error("items", "No hay insumos activos para este tipo de botiquín.");
        }
        if (errores.Count > 0)
            return UnprocessableEntity(new { success = false, errors = errores.ToDictionary(x => x.Key.TrimStart('.'), x => x.Value) });

        var existente = await db.BotiquinInspecciones.AsNoTracking()
            .Where(i => i.BotiquinId == botiquin!.Id && i.Anio == anio && i.Mes == mes)
            .Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
        if (existente is not null)
            return Conflict(new
            {
                success = false,
                message = $"El botiquín {botiquin!.Codigo} ya tiene su inspección de este mes.",
                data = new { id = existente },
            });

        var rutaFoto = await fotos.GuardarAsync(foto!, $"botiquines/{anio}-{mes:00}", botiquin!.Codigo.Replace('/', '-'), ct);
        if (rutaFoto is null)
            return UnprocessableEntity(new { success = false, errors = new Dictionary<string, string[]> { ["foto"] = ["La foto no es una imagen JPEG, PNG o WebP válida."] } });

        var userId = User.UserId();
        var usuario = await db.Users.AsNoTracking().Include(u => u.Personal).FirstOrDefaultAsync(u => u.Id == userId, ct);
        var inspeccion = new BotiquinInspeccion
        {
            LocalId = localId!,
            BotiquinId = botiquin.Id,
            Anio = anio,
            Mes = mes,
            FechaInspeccion = ahora,
            UserId = userId,
            PersonalId = usuario?.PersonalId,
            InspeccionadoPor = NombrePersona(usuario?.Personal) ?? usuario?.Name,
            Conforme = items.All(i => i.Cumple && !i.Vencido),
            Observaciones = string.IsNullOrEmpty(observaciones) ? null : observaciones,
            Foto = rutaFoto,
            Latitud = latitud,
            Longitud = longitud,
            Firma = firma,
            Items = items,
        };
        db.BotiquinInspecciones.Add(inspeccion);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Dos envíos a la vez del mismo botiquín: el índice único deja pasar solo uno.
            log.LogWarning(ex, "Inspección de botiquín duplicada {Codigo} {Anio}-{Mes}", botiquin.Codigo, anio, mes);
            return Conflict(new { success = false, message = $"El botiquín {botiquin.Codigo} ya tiene su inspección de este mes." });
        }

        inspeccion.Botiquin = botiquin;
        // El aviso no debe impedir el registro: la inspección ya está guardada.
        if (!inspeccion.Conforme)
        {
            try
            {
                var n = await Services.Notificaciones.CorreosBotiquin.EncolarNoConformeAsync(db, inspeccion, CancellationToken.None);
                if (n == 0) log.LogWarning("Botiquín {Codigo} no conforme: no hay responsables con avisos de botiquines", botiquin.Codigo);
            }
            catch (Exception ex) { log.LogError(ex, "No se pudo avisar del botiquín no conforme {Codigo}", botiquin.Codigo); }
        }
        return StatusCode(StatusCodes.Status201Created, new
        {
            success = true,
            message = inspeccion.Conforme ? "Inspección registrada: conforme" : "Inspección registrada: no conforme",
            data = Resumen(inspeccion),
        });
    }

    /// <summary>Foto del botiquín tomada en la inspección (las fotos son privadas: se piden con el token).</summary>
    [HttpGet("{id:long}/foto")]
    [RequiereBotiquin("botiquines.view", Inspeccionar, "botiquines.validar")]
    public async Task<IActionResult> Foto(long id, CancellationToken ct)
    {
        var i = await db.BotiquinInspecciones.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Foto, x.BotiquinId }).FirstOrDefaultAsync(ct);
        if (i is null || Alcance?.Incluye(i.BotiquinId) == false)
            return NotFound(new { success = false, message = "Foto no encontrada" });
        var bytes = await fotos.LeerImagenAsync(i.Foto, ct);
        if (bytes is null) return NotFound(new { success = false, message = "Foto no encontrada" });
        Response.Headers.CacheControl = "private, max-age=3600";
        Response.Headers.XContentTypeOptions = "nosniff";
        var tipo = FotoStorage.DetectarTipo(bytes) switch { "png" => "image/png", "webp" => "image/webp", _ => "image/jpeg" };
        return File(bytes, tipo);
    }

    /// <summary>Corrección: borra una inspección (queda en la base con deleted_at) para registrarla de nuevo.</summary>
    [HttpDelete("{id:long}")]
    [RequierePermiso("botiquines.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var i = await db.BotiquinInspecciones.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return NotFound(new { success = false, message = "Inspección no encontrada" });
        i.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Inspección eliminada" });
    }

    private static string? NombrePersona(Personal? p)
    {
        if (p is null) return null;
        var completo = string.Join(' ', new[] { p.Nombres, p.ApellidoPaterno, p.ApellidoMaterno }
            .Where(t => !string.IsNullOrWhiteSpace(t)));
        return string.IsNullOrWhiteSpace(completo) ? p.Name : completo;
    }

    private static object Resumen(BotiquinInspeccion i) => new
    {
        i.Id,
        i.LocalId,
        i.BotiquinId,
        Codigo = i.Botiquin?.Codigo,
        Tipo = i.Botiquin?.Tipo,
        Descripcion = i.Botiquin is null ? null : Dtos.BotiquinMapa.Descripcion(i.Botiquin),
        i.Anio,
        i.Mes,
        i.FechaInspeccion,
        i.InspeccionadoPor,
        i.Conforme,
        Faltantes = i.Items.Count(x => !x.Cumple),
        Vencidos = i.Items.Count(x => x.Vencido),
    };
}

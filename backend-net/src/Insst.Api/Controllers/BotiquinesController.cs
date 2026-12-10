using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Notificaciones;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Controllers;

/// <summary>
/// Catálogo de botiquines (SIG-FR-055) y sus QR. Ver lo pueden quienes mantienen el catálogo o
/// inspeccionan; crear, editar y borrar piden botiquines.create, .update y .delete.
/// Un botiquín fijo pide sede; uno portátil, placa. El código es único (sin contar los borrados).
/// </summary>
public class BotiquinesController(AppDbContext db, IOptions<OpcionesNotificaciones> avisos) : CatalogoControllerBase(db)
{
    private const string Ver = "botiquines.view";
    private AlcanceBotiquines? Alcance => HabilitacionesBotiquin.Alcance(HttpContext);
    private string FrontendUrl => avisos.Value.FrontendUrl;

    [HttpGet("botiquines")]
    [RequiereBotiquin(Ver, "botiquines.inspeccionar", "botiquines.create", "botiquines.update", "botiquines.validar")]
    public async Task<IActionResult> Lista([FromQuery] string? tipo, CancellationToken ct)
    {
        var q = Db.Botiquines.AsNoTracking().Include(b => b.Fundo).Include(b => b.Area).AsQueryable();
        if (Consulta("solo_activos", false)) q = q.Where(b => b.Activo);
        if (!string.IsNullOrWhiteSpace(tipo)) q = q.Where(b => b.Tipo == tipo);
        // Habilitado temporalmente: solo los botiquines que le asignaron.
        if (Alcance is { Todos: false } a) q = q.Where(b => a.Ids.Contains(b.Id));
        var lista = await q.OrderBy(b => b.Tipo).ThenBy(b => b.Codigo).ToListAsync(ct);
        var ultimas = await UltimasAsync(lista.Select(b => b.Id).ToList(), ct);
        return Ok(new
        {
            success = true,
            data = lista.Select(b => BotiquinMapa.Botiquin(b, EtiquetasQr.Url(FrontendUrl, b.Codigo), ultimas.GetValueOrDefault(b.Id))),
        });
    }

    [HttpGet("botiquines/{id:long}")]
    [RequiereBotiquin(Ver, "botiquines.inspeccionar", "botiquines.create", "botiquines.update", "botiquines.validar")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var b = await Db.Botiquines.AsNoTracking().Include(x => x.Fundo).Include(x => x.Area)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        return b is null || Alcance?.Incluye(b.Id) == false ? NoEncontrado("Botiquín no encontrado") : Ok(new { success = true, data = await DtoAsync(b, ct) });
    }

    /// <summary>Busca por código (lo que trae el QR) para abrir la inspección desde la app.</summary>
    [HttpGet("botiquines/codigo/{codigo}")]
    [RequiereBotiquin(Ver, "botiquines.inspeccionar", "botiquines.create", "botiquines.update", "botiquines.validar")]
    public async Task<IActionResult> PorCodigo(string codigo, CancellationToken ct)
    {
        var limpio = Normalizar(codigo);
        var b = await Db.Botiquines.AsNoTracking().Include(x => x.Fundo).Include(x => x.Area)
            .FirstOrDefaultAsync(x => x.Codigo == limpio, ct);
        return b is null || Alcance?.Incluye(b.Id) == false ? NoEncontrado("Botiquín no encontrado") : Ok(new { success = true, data = await DtoAsync(b, ct) });
    }

    [HttpPost("botiquines")]
    [RequierePermiso("botiquines.create")]
    public Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(null, cuerpo, ct);

    [HttpPut("botiquines/{id:long}")]
    [RequierePermiso("botiquines.update")]
    public Task<IActionResult> Editar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(id, cuerpo, ct);

    private async Task<IActionResult> Guardar(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var b = id is null ? new Botiquin() : await Db.Botiquines.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return NoEncontrado("Botiquín no encontrado");
        var nuevo = id is null;

        var (e, errores) = Leer(cuerpo);
        if (nuevo || e.Tiene("codigo"))
        {
            var codigo = e.Texto("codigo", requerido: true, max: 30);
            if (codigo is not null) b.Codigo = Normalizar(codigo);
        }
        if (nuevo || e.Tiene("tipo"))
        {
            var tipo = e.Texto("tipo", requerido: true, max: 10)?.ToLowerInvariant();
            if (tipo is not null && !ValoresBotiquin.Tipos.Contains(tipo)) e.Error("tipo", "El tipo debe ser fijo o portatil.");
            else if (tipo is not null) b.Tipo = tipo;
        }
        if (nuevo || e.Tiene("fundo_id")) b.FundoId = e.Entero("fundo_id");
        if (nuevo || e.Tiene("area_id")) b.AreaId = e.Entero("area_id");
        if (nuevo || e.Tiene("ubicacion")) b.Ubicacion = e.Texto("ubicacion", max: 150)?.Trim();
        if (nuevo || e.Tiene("placa")) b.Placa = e.Texto("placa", max: 20)?.Trim().ToUpperInvariant();
        if (nuevo || e.Tiene("marca")) b.Marca = e.Texto("marca", max: 60)?.Trim();
        if (nuevo || e.Tiene("tipo_vehiculo")) b.TipoVehiculo = e.Texto("tipo_vehiculo", max: 60)?.Trim();
        if (nuevo || e.Tiene("observaciones")) b.Observaciones = e.Texto("observaciones", max: 500)?.Trim();
        if (e.Tiene("activo")) b.Activo = e.Booleano("activo") ?? b.Activo;

        await Existe(e, "fundo_id", b.FundoId, Db.Fundos, ct);
        await Existe(e, "area_id", b.AreaId, Db.Areas, ct);
        if (b.Tipo == ValoresBotiquin.Fijo && b.FundoId is null && !errores.ContainsKey(".fundo_id"))
            e.Error("fundo_id", "Indica la sede del botiquín fijo.");
        if (b.Tipo == ValoresBotiquin.Portatil && string.IsNullOrWhiteSpace(b.Placa) && !errores.ContainsKey(".placa"))
            e.Error("placa", "Indica la placa del vehículo del botiquín portátil.");
        if (!string.IsNullOrEmpty(b.Codigo) && !errores.ContainsKey(".codigo")
            && await Db.Botiquines.AnyAsync(x => x.Codigo == b.Codigo && x.Id != b.Id, ct))
            e.Error("codigo", $"Ya existe un botiquín con el código {b.Codigo}.");
        if (errores.Count > 0) return Invalido(errores);

        if (nuevo) Db.Botiquines.Add(b);
        await Db.SaveChangesAsync(ct);
        await Db.Entry(b).Reference(x => x.Fundo).LoadAsync(ct);
        await Db.Entry(b).Reference(x => x.Area).LoadAsync(ct);
        var data = await DtoAsync(b, ct);
        return nuevo
            ? StatusCode(StatusCodes.Status201Created, new { success = true, message = "Botiquín creado exitosamente", data })
            : Ok(new { success = true, message = "Botiquín actualizado exitosamente", data });
    }

    /// <summary>Borrado lógico: sus inspecciones y usos quedan en el historial y el código se puede reutilizar.</summary>
    [HttpDelete("botiquines/{id:long}")]
    [RequierePermiso("botiquines.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var b = await Db.Botiquines.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return NoEncontrado("Botiquín no encontrado");
        b.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Botiquín eliminado exitosamente" });
    }

    /// <summary>PNG del QR de un botiquín, para compartirlo o imprimirlo suelto.</summary>
    [HttpGet("botiquines/{id:long}/qr")]
    [RequierePermiso(Ver, "botiquines.create", "botiquines.update")]
    public async Task<IActionResult> Qr(long id, CancellationToken ct)
    {
        var codigo = await Db.Botiquines.Where(x => x.Id == id).Select(x => x.Codigo).FirstOrDefaultAsync(ct);
        if (codigo is null) return NoEncontrado("Botiquín no encontrado");
        return File(EtiquetasQr.Png(EtiquetasQr.Url(FrontendUrl, codigo)), "image/png", $"QR-{codigo}.png");
    }

    /// <summary>
    /// Hoja Excel para imprimir las etiquetas QR. ids=1,2,3 imprime esos; sin ids, todos los activos
    /// (opcionalmente de un tipo).
    /// </summary>
    [HttpGet("botiquines/qr-imprimible")]
    [RequierePermiso(Ver, "botiquines.create", "botiquines.update")]
    public async Task<IActionResult> QrImprimible([FromQuery] string? ids, [FromQuery] string? tipo, CancellationToken ct)
    {
        var q = Db.Botiquines.AsNoTracking().Include(b => b.Fundo).Include(b => b.Area).AsQueryable();
        if (!string.IsNullOrWhiteSpace(ids))
        {
            var lista = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => long.TryParse(t, out var n) ? n : 0).Where(n => n > 0).Distinct().Take(500).ToList();
            q = q.Where(b => lista.Contains(b.Id));
        }
        else
        {
            q = q.Where(b => b.Activo);
            if (!string.IsNullOrWhiteSpace(tipo)) q = q.Where(b => b.Tipo == tipo);
        }
        var botiquines = await q.OrderBy(b => b.Tipo).ThenBy(b => b.Codigo).ToListAsync(ct);
        if (botiquines.Count == 0) return NoEncontrado("No hay botiquines para imprimir");
        return File(EtiquetasQr.HojaImprimible(botiquines, FrontendUrl),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"QR-botiquines-{DateTime.UtcNow.AddHours(-5):yyyyMMdd}.xlsx");
    }

    // ---------------------------------------------------------------- insumos

    [HttpGet("botiquin-insumos")]
    [RequiereBotiquin(Ver, "botiquines.inspeccionar", "botiquines.create", "botiquines.update", "botiquines.validar")]
    public async Task<IActionResult> Insumos([FromQuery] string? tipo, CancellationToken ct)
    {
        var q = Db.BotiquinInsumos.AsNoTracking();
        if (Consulta("solo_activos", false)) q = q.Where(i => i.Activo);
        if (!string.IsNullOrWhiteSpace(tipo)) q = q.Where(i => i.Tipo == tipo);
        var data = await q.OrderBy(i => i.Tipo).ThenBy(i => i.Orden).ThenBy(i => i.Id).ToListAsync(ct);
        return Ok(new { success = true, data = data.Select(BotiquinMapa.Insumo) });
    }

    [HttpGet("botiquin-insumos/{id:long}")]
    [RequiereBotiquin(Ver, "botiquines.inspeccionar", "botiquines.create", "botiquines.update", "botiquines.validar")]
    public async Task<IActionResult> Insumo(long id, CancellationToken ct)
    {
        var i = await Db.BotiquinInsumos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return i is null ? NoEncontrado("Insumo no encontrado") : Ok(new { success = true, data = BotiquinMapa.Insumo(i) });
    }

    [HttpPost("botiquin-insumos")]
    [RequierePermiso("botiquines.create")]
    public Task<IActionResult> CrearInsumo([FromBody] JsonElement cuerpo, CancellationToken ct) => GuardarInsumo(null, cuerpo, ct);

    [HttpPut("botiquin-insumos/{id:long}")]
    [RequierePermiso("botiquines.update")]
    public Task<IActionResult> EditarInsumo(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => GuardarInsumo(id, cuerpo, ct);

    private async Task<IActionResult> GuardarInsumo(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var i = id is null ? new BotiquinInsumo() : await Db.BotiquinInsumos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return NoEncontrado("Insumo no encontrado");
        var nuevo = id is null;

        var (e, errores) = Leer(cuerpo);
        if (nuevo || e.Tiene("tipo"))
        {
            var tipo = e.Texto("tipo", requerido: true, max: 10)?.ToLowerInvariant();
            if (tipo is not null && !ValoresBotiquin.Tipos.Contains(tipo)) e.Error("tipo", "El tipo debe ser fijo o portatil.");
            else if (tipo is not null) i.Tipo = tipo;
        }
        if (nuevo || e.Tiene("nombre")) i.Nombre = e.Texto("nombre", requerido: true, max: 150)?.Trim() ?? i.Nombre;
        if (nuevo || e.Tiene("minimo"))
        {
            var m = e.Entero("minimo", requerido: true);
            if (m is < 0 or > 10_000) e.Error("minimo", "El mínimo debe estar entre 0 y 10000.");
            else if (m is not null) i.Minimo = (int)m;
        }
        if (nuevo || e.Tiene("unidad")) i.Unidad = e.Texto("unidad", requerido: true, max: 20)?.Trim() ?? i.Unidad;
        if (nuevo || e.Tiene("presentacion")) i.Presentacion = e.Texto("presentacion", max: 100)?.Trim();
        if (e.Tiene("controla_vencimiento")) i.ControlaVencimiento = e.Booleano("controla_vencimiento") ?? i.ControlaVencimiento;
        if (e.Tiene("activo")) i.Activo = e.Booleano("activo") ?? i.Activo;
        long? orden = e.Tiene("orden") ? e.Entero("orden") : null;
        if (orden is < 0 or > 1000) e.Error("orden", "El orden debe estar entre 0 y 1000.");
        if (errores.Count > 0) return Invalido(errores);

        if (orden is not null) i.Orden = (int)orden;
        else if (nuevo)
            i.Orden = (await Db.BotiquinInsumos.Where(x => x.Tipo == i.Tipo).MaxAsync(x => (int?)x.Orden, ct) ?? 0) + 1;

        if (nuevo) Db.BotiquinInsumos.Add(i);
        await Db.SaveChangesAsync(ct);
        var data = BotiquinMapa.Insumo(i);
        return nuevo
            ? StatusCode(StatusCodes.Status201Created, new { success = true, message = "Insumo creado exitosamente", data })
            : Ok(new { success = true, message = "Insumo actualizado exitosamente", data });
    }

    /// <summary>Borrado lógico: las inspecciones ya registradas guardan su propia copia del insumo.</summary>
    [HttpDelete("botiquin-insumos/{id:long}")]
    [RequierePermiso("botiquines.delete")]
    public async Task<IActionResult> BorrarInsumo(long id, CancellationToken ct)
    {
        var i = await Db.BotiquinInsumos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return NoEncontrado("Insumo no encontrado");
        i.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Insumo eliminado exitosamente" });
    }

    // ---------------------------------------------------------------- apoyo

    /// <summary>Códigos en mayúsculas y sin espacios: «bot-0001 » y «BOT-0001» son el mismo.</summary>
    internal static string Normalizar(string codigo) => codigo.Trim().ToUpperInvariant();

    private async Task<BotiquinDto> DtoAsync(Botiquin b, CancellationToken ct)
    {
        var ultimas = await UltimasAsync([b.Id], ct);
        return BotiquinMapa.Botiquin(b, EtiquetasQr.Url(FrontendUrl, b.Codigo), ultimas.GetValueOrDefault(b.Id));
    }

    /// <summary>Última inspección (año y mes más recientes) de cada botiquín.</summary>
    private async Task<Dictionary<long, BotiquinUltimaInspeccion>> UltimasAsync(List<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var filas = await Db.BotiquinInspecciones.AsNoTracking()
            .Where(i => ids.Contains(i.BotiquinId))
            .GroupBy(i => i.BotiquinId)
            .Select(g => g.OrderByDescending(i => i.Anio).ThenByDescending(i => i.Mes)
                .Select(i => new { i.BotiquinId, i.Id, i.Anio, i.Mes, i.Conforme, i.FechaInspeccion }).First())
            .ToListAsync(ct);
        return filas.ToDictionary(f => f.BotiquinId, f => new BotiquinUltimaInspeccion(f.Id, f.Anio, f.Mes, f.Conforme, f.FechaInspeccion));
    }
}

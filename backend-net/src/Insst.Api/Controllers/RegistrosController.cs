using System.Globalization;
using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>
/// Registros (módulo heredado), las rutas que usa la app: la lista paginada (se pide justo después
/// de iniciar sesión), crear y las estadísticas. Mismo JSON que RegistroController de Laravel.
/// Cada usuario solo ve y crea sus propios registros.
///
/// Corregido respecto a Laravel:
/// - Un local_id de otro usuario no devuelve el registro ajeno: responde 409.
/// - fecha_fin incluye el día completo (antes terminaba a las 00:00 de ese día).
/// - La campaña y la sede deben existir y no estar borradas; per_page se limita a 1–500.
/// No se migran show, update y destroy por id: la app no los usa.
/// </summary>
public class RegistrosController(AppDbContext db) : CatalogoControllerBase(db)
{
    [HttpGet("registros")]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var porPagina = Numero("per_page", 50, 1, 500, errores);
        var pagina = Numero("page", 1, 1, int.MaxValue, errores);
        var inicio = Dia("fecha_inicio", errores);
        var fin = Request.Query.ContainsKey("fecha_fin") && Request.Query["fecha_fin"].ToString().Length > 0
            ? Dia("fecha_fin", errores) : inicio;
        if (errores.Count > 0) return Invalido(errores);

        var userId = User.UserId();
        var q = Db.Registros.AsNoTracking().Where(r => r.UserId == userId);
        if (Request.Query.ContainsKey("synced"))
        {
            var synced = Consulta("synced", false);
            q = q.Where(r => r.Synced == synced);
        }
        if (inicio is { } desde)
        {
            var hasta = (fin ?? desde).AddDays(1);
            q = q.Where(r => r.FechaRegistro >= desde && r.FechaRegistro < hasta);
        }

        var total = await q.CountAsync(ct);
        var data = await Proyectar(q.OrderByDescending(r => r.FechaRegistro).ThenByDescending(r => r.Id)
            .Skip((pagina - 1) * porPagina).Take(porPagina)).ToListAsync(ct);

        return Ok(new
        {
            success = true,
            data,
            pagination = new
            {
                total,
                per_page = porPagina,
                current_page = pagina,
                last_page = Math.Max(1, (int)Math.Ceiling(total / (double)porPagina)),
            },
        });
    }

    [HttpGet("registros/estadisticas")]
    public async Task<IActionResult> Estadisticas(CancellationToken ct)
    {
        var userId = User.UserId();
        var q = Db.Registros.AsNoTracking().Where(r => r.UserId == userId);
        var total = await q.CountAsync(ct);
        var sincronizados = await q.CountAsync(r => r.Synced, ct);
        var ultimos = await Proyectar(q.OrderByDescending(r => r.FechaRegistro).ThenByDescending(r => r.Id).Take(5)).ToListAsync(ct);
        return Ok(new
        {
            success = true,
            data = new { total, sincronizados, pendientes = total - sincronizados, ultimos_registros = ultimos },
        });
    }

    [HttpPost("registros")]
    public async Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var (e, errores) = Leer(cuerpo);
        var localId = e.Texto("local_id", max: 36);
        if (localId is not null && !e.EsUuid(localId)) e.Error("local_id", "El campo local_id debe ser un UUID.");
        var campaniaId = e.Entero("campania_id", requerido: true);
        var fundoId = e.Entero("fundo_id", requerido: true);
        var cantidad = e.Decimal("cantidad", requerido: true);
        if (cantidad < 0) e.Error("cantidad", "El campo cantidad debe ser al menos 0.");
        else if (cantidad >= 100_000_000m) e.Error("cantidad", "El campo cantidad es demasiado grande.");
        var tractor = e.Texto("numero_tractor", max: 255);
        var observaciones = e.Texto("observaciones");
        var fecha = e.Fecha("fecha_registro");
        await Existe(e, "campania_id", campaniaId, Db.Campanias, ct);
        await Existe(e, "fundo_id", fundoId, Db.Fundos, ct);
        if (errores.Count > 0) return Invalido(errores);

        var userId = User.UserId();
        if (localId is not null)
        {
            var existente = await Db.Registros.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(r => r.LocalId == localId, ct);
            if (existente is not null && existente.UserId != userId)
                return Conflict(new { success = false, message = "El local_id ya pertenece a otro registro" });
            if (existente is not null)
            {
                var previo = await Proyectar(Db.Registros.IgnoreQueryFilters().AsNoTracking().Where(r => r.Id == existente.Id)).FirstAsync(ct);
                return Ok(new { success = true, message = "Registro ya existe (sincronizado previamente)", data = previo });
            }
        }

        // Como Laravel: creado desde el servidor (sin local_id) queda sincronizado.
        var registro = new Registro
        {
            LocalId = localId, UserId = userId, CampaniaId = campaniaId!.Value, FundoId = fundoId!.Value,
            Cantidad = cantidad!.Value, NumeroTractor = tractor, Observaciones = observaciones,
            FechaRegistro = fecha is { } f ? Fechas.Muro(f) : DateTime.Now,
            Synced = localId is null, SyncedAt = localId is null ? DateTime.UtcNow : null,
        };
        Db.Registros.Add(registro);
        await Db.SaveChangesAsync(ct);

        var data = await Proyectar(Db.Registros.AsNoTracking().Where(r => r.Id == registro.Id)).FirstAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { success = true, message = "Registro creado exitosamente", data });
    }

    private static IQueryable<RegistroDto> Proyectar(IQueryable<Registro> q) =>
        q.Select(r => new RegistroDto(r.Id, r.LocalId, r.UserId, r.CampaniaId, r.FundoId, r.Cantidad,
            r.NumeroTractor, r.Observaciones, r.FechaRegistro, r.Synced, r.SyncedAt, r.CreatedAt, r.UpdatedAt,
            r.DeletedAt,
            r.User == null ? null : new UserMini(r.User.Id, r.User.Name, r.User.Email),
            r.Campania == null ? null : new CampaniaMini(r.Campania.Id, r.Campania.Nombre),
            r.Fundo == null ? null : new FundoMini(r.Fundo.Id, r.Fundo.Nombre)));

    private int Numero(string nombre, int porDefecto, int minimo, int maximo, Dictionary<string, string[]> errores)
    {
        var texto = Request.Query[nombre].ToString();
        if (texto.Length == 0) return porDefecto;
        if (int.TryParse(texto, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= minimo && n <= maximo) return n;
        errores[nombre] = [$"El campo {nombre} debe ser un número entre {minimo} y {maximo}."];
        return porDefecto;
    }

    private DateTime? Dia(string nombre, Dictionary<string, string[]> errores)
    {
        var texto = Request.Query[nombre].ToString();
        if (texto.Length == 0) return null;
        if (DateTime.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d.Date;
        errores[nombre] = [$"El campo {nombre} no es una fecha válida."];
        return null;
    }
}

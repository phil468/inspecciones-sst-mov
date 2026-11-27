using Insst.Api.Data;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>Historial de cambios de las inspecciones. Solo para el rol Administrador.</summary>
[ApiController]
[Authorize(Roles = "Administrador")]
[Route("api/v1/auditoria")]
public class AuditoriaController(AppDbContext db) : ControllerBase
{
    /// <param name="inspeccion_id">Solo esa inspección.</param>
    /// <param name="q">Busca en el usuario, el detalle y la sede.</param>
    /// <param name="desde">Fecha (AAAA-MM-DD, hora de Lima) desde la que buscar.</param>
    /// <param name="hasta">Fecha (AAAA-MM-DD, hora de Lima) hasta la que buscar, incluida.</param>
    [HttpGet("inspecciones")]
    public async Task<IActionResult> Listar(
        [FromQuery] long? inspeccion_id, [FromQuery] string? q, [FromQuery] string? accion,
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta,
        [FromQuery] int page = 1, [FromQuery] int per_page = 50, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        per_page = Math.Clamp(per_page, 1, 200);

        var consulta =
            from a in db.AuditoriaInspecciones.AsNoTracking()
            join i in db.Inspecciones.AsNoTracking().IgnoreQueryFilters() on a.InspeccionId equals i.Id into ins
            from i in ins.DefaultIfEmpty()
            select new
            {
                a.Id, a.InspeccionId, a.UserId, a.Usuario, a.Accion, a.Detalle, a.Ip, a.CreatedAt,
                Sede = i == null ? null
                    : db.Fundos.IgnoreQueryFilters().Where(f => f.Id == i.FundoId).Select(f => f.Nombre).FirstOrDefault() ?? i.SedeOtro,
                FechaInspeccion = i == null ? null : i.FechaHoraInspeccion,
                Borrada = i == null || i.DeletedAt != null,
            };

        if (inspeccion_id is { } id) consulta = consulta.Where(x => x.InspeccionId == id);
        if (!string.IsNullOrWhiteSpace(accion)) consulta = consulta.Where(x => x.Accion == accion);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var texto = q.Trim();
            consulta = consulta.Where(x => (x.Usuario != null && x.Usuario.Contains(texto))
                || (x.Detalle != null && x.Detalle.Contains(texto))
                || (x.Sede != null && x.Sede.Contains(texto)));
        }
        // Los días se cuentan en hora de Lima; en la base la fecha está en UTC.
        if (desde is { } d)
        {
            var inicio = DesdeLima(d);
            consulta = consulta.Where(x => x.CreatedAt >= inicio);
        }
        if (hasta is { } h)
        {
            var fin = DesdeLima(h.AddDays(1));
            consulta = consulta.Where(x => x.CreatedAt < fin);
        }

        var total = await consulta.CountAsync(ct);
        var filas = await consulta.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * per_page).Take(per_page).ToListAsync(ct);

        return Ok(new
        {
            success = true,
            data = filas.Select(x => new
            {
                x.Id,
                inspeccion_id = x.InspeccionId,
                user_id = x.UserId,
                usuario = x.Usuario,
                accion = x.Accion,
                accion_nombre = Auditoria.Nombres.GetValueOrDefault(x.Accion, x.Accion),
                detalle = x.Detalle,
                ip = x.Ip,
                created_at = Fechas.IsoUtc(x.CreatedAt),
                sede = x.Sede,
                fecha_inspeccion = x.FechaInspeccion is { } f ? Fechas.IsoUtc(f) : null,
                inspeccion_borrada = x.Borrada,
            }),
            acciones = Auditoria.Nombres.Select(n => new { valor = n.Key, nombre = n.Value }),
            pagination = new { total, per_page, current_page = page, last_page = Math.Max(1, (int)Math.Ceiling(total / (double)per_page)) },
        });
    }

    private static DateTime DesdeLima(DateOnly dia) =>
        TimeZoneInfo.ConvertTimeToUtc(dia.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), EstadosHallazgo.ZonaLima);
}

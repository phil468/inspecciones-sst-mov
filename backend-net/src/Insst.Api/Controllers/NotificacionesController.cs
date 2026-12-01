using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>
/// Envío manual de avisos por correo y push. Cada pedido encola correos para varias personas,
/// por eso tiene su propio límite (10 por minuto por usuario), que Laravel no tenía.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1")]
[EnableRateLimiting(LimiteNotificaciones)]
public class NotificacionesController(AppDbContext db, INotificador notificador) : ControllerBase
{
    public const string LimiteNotificaciones = "notificaciones";
    private const int MaxInspeccionesMasivas = 100;

    /// <summary>
    /// Botón "Enviar notificaciones" de la lista. La app manda el local_id. Pueden enviarlas
    /// quien creó la inspección, sus inspectores o un Administrador.
    /// </summary>
    [HttpPost("inspecciones/{localId}/notificar")]
    public async Task<IActionResult> Notificar(string localId, CancellationToken ct)
    {
        var inspeccion = await db.Inspecciones.AsNoTracking().Where(i => i.LocalId == localId)
            .Select(i => new { i.Id, i.UserId, Inspectores = i.Inspectores.Select(x => x.PersonalId).ToList() })
            .FirstOrDefaultAsync(ct);
        if (inspeccion is null)
            return NotFound(new { success = false, message = "Inspección no encontrada" });

        var personalId = await Inspecciones.PersonalIdAsync(db, User, ct);
        var esInspector = personalId is { } p && inspeccion.Inspectores.Contains(p);
        if (inspeccion.UserId != User.UserId() && !Inspecciones.EsAdministrador(User) && !esInspector)
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                message = "No tienes permisos para enviar notificaciones de esta inspección",
            });

        var resultado = await notificador.NotificarInspeccionAsync(inspeccion.Id, ct);
        await Auditoria.AgregarAsync(db, HttpContext, inspeccion.Id, Auditoria.Acciones.Notificada,
            [$"Notificaciones enviadas: {resultado.Enviadas}"], ct);
        await db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = $"Se enviaron {resultado.Enviadas} notificaciones", data = resultado });
    }

    /// <summary>
    /// Historial de avisos por correo de una inspección: a quién, a qué correo, su puesto y rol, cuándo y
    /// quién lo envió. Lo ven quien creó la inspección, sus inspectores y los administradores.
    /// </summary>
    [HttpGet("inspecciones/{localId}/notificaciones")]
    public async Task<IActionResult> Historial(string localId, CancellationToken ct)
    {
        var inspeccion = await db.Inspecciones.AsNoTracking().Where(i => i.LocalId == localId)
            .Select(i => new { i.Id, i.UserId, Inspectores = i.Inspectores.Select(x => x.PersonalId).ToList() })
            .FirstOrDefaultAsync(ct);
        if (inspeccion is null) return NotFound(new { success = false, message = "Inspección no encontrada" });

        var personalId = await Inspecciones.PersonalIdAsync(db, User, ct);
        var esInspector = personalId is { } p && inspeccion.Inspectores.Contains(p);
        if (inspeccion.UserId != User.UserId() && !Inspecciones.EsAdministrador(User) && !esInspector)
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "No tienes permiso para ver los avisos de esta inspección" });

        var filas = await db.NotificationLogs.AsNoTracking()
            .Where(l => l.InspeccionId == inspeccion.Id && l.Canal == "email")
            .OrderByDescending(l => l.Id).Take(300)
            .Select(l => new
            {
                l.Id, l.PersonalId, l.Destinatario, l.Correo, l.Cargo, l.Rol, l.Estado, l.Motivo,
                l.EnviadoPor, l.EnviadoAt, l.CreatedAt, l.ResultadosCount,
                Nombre = l.Destinatario ?? db.Personal.Where(x => x.Id == l.PersonalId).Select(x => x.Name).FirstOrDefault(),
            })
            .ToListAsync(ct);
        return Ok(new
        {
            success = true,
            data = filas.Select(l => new
            {
                id = l.Id, personal_id = l.PersonalId, destinatario = l.Nombre, correo = l.Correo, cargo = l.Cargo, rol = l.Rol,
                estado = l.Estado, motivo = l.Motivo, hallazgos = l.ResultadosCount, enviado_por = l.EnviadoPor,
                solicitado_at = l.CreatedAt is { } c ? Fechas.IsoUtc(c) : null,
                enviado_at = l.EnviadoAt is { } e ? Fechas.IsoUtc(e) : null,
            }),
        });
    }

    /// <summary>Varias inspecciones por id de servidor. Solo las propias, o todas para un Administrador.</summary>
    [HttpPost("notificaciones/masivas")]
    public async Task<IActionResult> Masivas([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var lista = new Entrada(cuerpo, "", errores).Lista("inspeccion_ids");
        if (lista is null && errores.Count == 0) errores["inspeccion_ids"] = ["El campo inspeccion_ids es obligatorio."];
        var ids = lista?.Select((e, i) => (Indice: i, Id: LeerId(e.Objeto))).ToList() ?? [];
        foreach (var (indice, id) in ids.Where(x => x.Id is null))
            errores[$"inspeccion_ids.{indice}"] = [$"El campo inspeccion_ids.{indice} debe ser un número entero."];
        if (ids.Count > MaxInspeccionesMasivas)
            errores["inspeccion_ids"] = [$"El campo inspeccion_ids no debe tener más de {MaxInspeccionesMasivas} elementos."];

        var unicos = ids.Where(x => x.Id is not null).Select(x => x.Id!.Value).Distinct().ToList();
        var existentes = await db.Inspecciones.AsNoTracking().Where(i => unicos.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i.UserId, ct);
        foreach (var (indice, id) in ids.Where(x => x.Id is not null && !existentes.ContainsKey(x.Id.Value)))
            errores[$"inspeccion_ids.{indice}"] = [$"El campo inspeccion_ids.{indice} seleccionado no es válido."];

        if (errores.Count > 0)
        {
            var limpios = errores.ToDictionary(e => e.Key.TrimStart('.'), e => e.Value);
            return UnprocessableEntity(new { message = limpios.First().Value[0], errors = limpios });
        }

        var admin = Inspecciones.EsAdministrador(User);
        var total = 0;
        var detalles = new List<object>();
        foreach (var id in unicos.Where(id => admin || existentes[id] == User.UserId()))
        {
            var r = await notificador.NotificarInspeccionAsync(id, ct);
            total += r.Enviadas;
            detalles.Add(new { inspeccion_id = id, enviadas = r.Enviadas });
        }

        return Ok(new
        {
            success = true,
            message = $"Se enviaron {total} notificaciones en total",
            data = new { total_enviadas = total, inspecciones_procesadas = detalles.Count, detalles },
        });
    }

    private static long? LeerId(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number when e.TryGetInt64(out var n) => n,
        JsonValueKind.String when long.TryParse(e.GetString(), out var n) => n,
        _ => null,
    };
}

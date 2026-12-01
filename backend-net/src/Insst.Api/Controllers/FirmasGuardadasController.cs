using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>
/// Firma guardada de cualquier persona, desde el formulario de inspección: quien registra la
/// inspección puede guardar la firma que la persona acaba de dibujar (si ella lo acepta en ese
/// momento) y reutilizarla cuando vuelva a elegirla. Cada uso queda en la auditoría de la inspección.
///
/// - Ver y guardar piden permiso para crear o editar inspecciones.
/// - Una firma que la persona guardó desde su propia cuenta («Mi firma») solo la cambia ella.
/// - Borrarla: la propia persona (en «Mi firma») o un administrador.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/firmas-guardadas")]
public class FirmasGuardadasController(AppDbContext db, ILogger<FirmasGuardadasController> log) : ControllerBase
{
    private bool PuedeFirmar => User.TienePermiso("inspecciones.create") || User.TienePermiso("inspecciones.update")
        || Inspecciones.EsAdministrador(User);

    private ObjectResult SinPermiso() => StatusCode(StatusCodes.Status403Forbidden,
        new { success = false, message = "No tienes permiso para usar firmas guardadas." });

    /// <summary>Firmas vigentes de las personas indicadas (?ids=1,2,3). Las que no tienen, no vienen.</summary>
    [HttpGet]
    public async Task<IActionResult> Ver([FromQuery] string? ids, CancellationToken ct)
    {
        if (!PuedeFirmar) return SinPermiso();
        var lista = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => long.TryParse(t, out var v) ? v : 0).Where(v => v > 0).Distinct().Take(50).ToList();
        if (lista.Count == 0) return Ok(new { success = true, data = Array.Empty<object>() });

        var firmas = await db.FirmasGuardadas.AsNoTracking()
            .Where(f => lista.Contains(f.PersonalId) && f.ConsentimientoVersion == MiFirmaController.VersionConsentimiento)
            .Select(f => new { f.PersonalId, f.Firma, f.ConsentimientoAt, f.UserId })
            .ToListAsync(ct);
        var propias = await PropiasAsync(firmas.Select(f => (f.PersonalId, f.UserId)), ct);
        return Ok(new
        {
            success = true,
            data = firmas.Select(f => new
            {
                personal_id = f.PersonalId,
                firma = f.Firma,
                consentimiento_at = Fechas.IsoUtc(f.ConsentimientoAt),
                guardada_por_la_persona = propias.Contains(f.PersonalId),
            }),
        });
    }

    /// <summary>Guarda la firma de la persona con su consentimiento, dado en el momento.</summary>
    [HttpPut("{personalId:long}")]
    [RequestSizeLimit(3_000_000)]
    public async Task<IActionResult> Guardar(long personalId, [FromBody] GuardarFirmaRequest? body, CancellationToken ct)
    {
        if (!PuedeFirmar) return SinPermiso();
        if (body?.Consentimiento != true || body.Version != MiFirmaController.VersionConsentimiento)
            return UnprocessableEntity(new { success = false, message = "La persona debe aceptar el consentimiento para guardar su firma." });
        if (string.IsNullOrEmpty(body.Firma) || !MiFirmaController.EsImagen(body.Firma))
            return UnprocessableEntity(new { success = false, message = "La firma no es una imagen válida." });
        if (!await db.Personal.AnyAsync(p => p.Id == personalId, ct))
            return NotFound(new { success = false, message = "Personal no encontrado" });

        var userId = User.UserId();
        var firma = await db.FirmasGuardadas.FirstOrDefaultAsync(f => f.PersonalId == personalId, ct);
        if (firma is not null && firma.UserId != userId
            && (await PropiasAsync([(firma.PersonalId, firma.UserId)], ct)).Count > 0)
            return Conflict(new
            {
                success = false,
                message = "Esta persona guardó su firma desde su cuenta: solo ella puede cambiarla (en «Mi firma»).",
            });

        if (firma is null)
        {
            firma = new FirmaGuardada { PersonalId = personalId };
            db.FirmasGuardadas.Add(firma);
        }
        firma.UserId = userId;
        firma.Firma = body.Firma;
        firma.ConsentimientoAt = MiFirmaController.MomentoConsentimiento(body.ConsentimientoAt);
        firma.ConsentimientoVersion = MiFirmaController.VersionConsentimiento;
        firma.ConsentimientoIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        await db.SaveChangesAsync(ct);
        log.LogInformation("Firma de la persona {PersonalId} guardada con su consentimiento por el usuario {UserId}", personalId, userId);
        return Ok(new { success = true, message = "Firma guardada", data = new { consentimiento_at = Fechas.IsoUtc(firma.ConsentimientoAt) } });
    }

    /// <summary>Un administrador borra la firma guardada de una persona (p. ej. si lo pide).</summary>
    [HttpDelete("{personalId:long}")]
    public async Task<IActionResult> Borrar(long personalId, CancellationToken ct)
    {
        if (!Inspecciones.EsAdministrador(User))
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Solo un administrador puede borrar firmas de otras personas." });
        var borradas = await db.FirmasGuardadas.Where(f => f.PersonalId == personalId).ExecuteDeleteAsync(ct);
        if (borradas > 0) log.LogInformation("Firma de la persona {PersonalId} borrada por el usuario {UserId}", personalId, User.UserId());
        return Ok(new { success = true, message = borradas > 0 ? "Firma borrada" : "La persona no tenía firma guardada" });
    }

    /// <summary>Personas cuya firma la guardó su propia cuenta.</summary>
    private async Task<HashSet<long>> PropiasAsync(IEnumerable<(long PersonalId, long UserId)> firmas, CancellationToken ct)
    {
        var pares = firmas.ToList();
        if (pares.Count == 0) return [];
        var usuarios = pares.Select(p => p.UserId).Distinct().ToList();
        var cuentas = await db.Users.AsNoTracking().Where(u => usuarios.Contains(u.Id) && u.PersonalId != null)
            .Select(u => new { u.Id, u.PersonalId }).ToListAsync(ct);
        return pares.Where(p => cuentas.Any(c => c.Id == p.UserId && c.PersonalId == p.PersonalId))
            .Select(p => p.PersonalId).ToHashSet();
    }
}

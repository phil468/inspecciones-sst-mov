using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <param name="ConsentimientoAt">Cuándo aceptó, si fue sin conexión (se guarda al sincronizar).</param>
public record GuardarFirmaRequest(string? Firma, bool? Consentimiento, string? Version, DateTimeOffset? ConsentimientoAt = null);

/// <summary>
/// Firma guardada de la persona que inició sesión, para reutilizarla al firmar inspecciones.
/// Solo se guarda con consentimiento expreso (Ley 29733) y la persona puede borrarla cuando quiera.
/// Quien registra una inspección también puede usarla (ver <see cref="FirmasGuardadasController"/>).
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/mi-firma")]
public class MiFirmaController(AppDbContext db, ILogger<MiFirmaController> log) : ControllerBase
{
    /// <summary>Cambia la versión si cambia el texto: se vuelve a pedir el consentimiento.</summary>
    public const string VersionConsentimiento = "2026-11";

    public const string TextoConsentimiento =
        "Autorizo a Movitecnica S.A. a guardar la imagen de mi firma en el sistema de Inspecciones SST " +
        "con el único fin de colocarla en los registros de inspección en los que yo participe (como inspector, " +
        "responsable o responsable del registro). Quien registra esas inspecciones puede colocarla y cada uso " +
        "queda en la auditoría del sistema. Se guarda en los servidores de la empresa y puedo pedir que se borre " +
        "cuando quiera, desde «Mi firma» o a un administrador. Las inspecciones que ya firmé conservan su firma. " +
        "(Ley N.° 29733, de Protección de Datos Personales)";

    private const int MaxBytes = 1_000_000;

    [HttpGet]
    public async Task<IActionResult> Ver(CancellationToken ct)
    {
        var personalId = await Inspecciones.PersonalIdAsync(db, User, ct);
        var firma = personalId is { } pid
            ? await db.FirmasGuardadas.AsNoTracking().FirstOrDefaultAsync(f => f.PersonalId == pid, ct)
            : null;
        var vigente = firma is not null && firma.ConsentimientoVersion == VersionConsentimiento;
        // Solo al personal inspector se le pide registrar su firma; el resto firma en la inspección.
        var esInspector = personalId is { } idFicha && await db.Personal.AnyAsync(p => p.Id == idFicha && p.Inspector, ct);
        return Ok(new
        {
            success = true,
            data = new
            {
                vinculado = personalId is not null,
                es_inspector = esInspector,
                tiene = vigente,
                firma = vigente ? firma!.Firma : null,
                consentimiento_at = vigente ? Fechas.IsoUtc(firma!.ConsentimientoAt) : null,
                version = VersionConsentimiento,
                texto = TextoConsentimiento,
            },
        });
    }

    [HttpPut]
    [RequestSizeLimit(3_000_000)]
    public async Task<IActionResult> Guardar([FromBody] GuardarFirmaRequest? body, CancellationToken ct)
    {
        if (body?.Consentimiento != true || body.Version != VersionConsentimiento)
            return UnprocessableEntity(new { success = false, message = "Para guardar tu firma debes aceptar el consentimiento." });
        if (string.IsNullOrEmpty(body.Firma) || !EsImagen(body.Firma))
            return UnprocessableEntity(new { success = false, message = "La firma no es una imagen válida." });

        var personalId = await Inspecciones.PersonalIdAsync(db, User, ct);
        if (personalId is not { } pid)
            return UnprocessableEntity(new { success = false, message = "Tu usuario no está vinculado a una ficha de personal. Pide al administrador que la vincule." });

        var firma = await db.FirmasGuardadas.FirstOrDefaultAsync(f => f.PersonalId == pid, ct);
        if (firma is null)
        {
            firma = new FirmaGuardada { PersonalId = pid };
            db.FirmasGuardadas.Add(firma);
        }
        firma.UserId = User.UserId();
        firma.Firma = body.Firma;
        firma.ConsentimientoAt = MomentoConsentimiento(body.ConsentimientoAt);
        firma.ConsentimientoVersion = VersionConsentimiento;
        firma.ConsentimientoIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        await db.SaveChangesAsync(ct);
        log.LogInformation("Firma guardada con consentimiento por el usuario {UserId}", firma.UserId);
        return Ok(new { success = true, message = "Firma guardada", data = new { consentimiento_at = Fechas.IsoUtc(firma.ConsentimientoAt) } });
    }

    /// <summary>Retira el consentimiento: borra la firma guardada.</summary>
    [HttpDelete]
    public async Task<IActionResult> Borrar(CancellationToken ct)
    {
        var personalId = await Inspecciones.PersonalIdAsync(db, User, ct);
        var borradas = personalId is { } pid
            ? await db.FirmasGuardadas.Where(f => f.PersonalId == pid).ExecuteDeleteAsync(ct)
            : 0;
        if (borradas > 0) log.LogInformation("Firma guardada borrada por el usuario {UserId}", User.UserId());
        return Ok(new { success = true, message = borradas > 0 ? "Firma borrada" : "No tenías una firma guardada" });
    }

    /// <summary>La hora del dispositivo si aceptó sin conexión (en los últimos 30 días); si no, la del servidor.</summary>
    public static DateTime MomentoConsentimiento(DateTimeOffset? enDispositivo)
    {
        var ahora = DateTime.UtcNow;
        if (enDispositivo is not { } d) return ahora;
        var utc = d.UtcDateTime;
        return utc <= ahora.AddMinutes(5) && utc >= ahora.AddDays(-30) ? utc : ahora;
    }

    /// <summary>Data URL o base64 de una imagen PNG, JPEG o WebP de hasta 1 MB.</summary>
    public static bool EsImagen(string base64)
    {
        var coma = base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? base64.IndexOf(',') : -1;
        var contenido = coma >= 0 ? base64[(coma + 1)..] : base64;
        if (contenido.Length > MaxBytes * 4 / 3 + 4) return false;
        try
        {
            var bytes = Convert.FromBase64String(contenido);
            return bytes.Length is > 0 and <= MaxBytes && FotoStorage.DetectarTipo(bytes) is not null;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

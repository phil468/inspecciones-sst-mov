using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Services.Notificaciones;
using Insst.Api.Services.Salud;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Insst.Api.Controllers;

/// <summary>
/// Salud de la app para los administradores: secretos de Microsoft (vencimiento y validez),
/// directorio del .31 y cola de correos. /api/health sigue siendo la comprobación pública y mínima.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/salud")]
[RequierePermiso("roles.update", "users.update")]
public class SaludController(RevisionSalud revision, AppDbContext db, ILogger<SaludController> log) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get([FromServices] ReporteDiario reporte, CancellationToken ct)
    {
        var chequeos = await revision.RevisarAsync(ct);
        var sincronizaciones = reporte.Sincronizaciones(DateTime.UtcNow)
            .Select(s => new { tarea = s.Tarea, estado = s.Estado, detalle = s.Detalle }).ToList();
        var estados = chequeos.Select(c => c.estado).Concat(sincronizaciones.Select(s => s.estado)).ToList();
        var estado = estados.Contains("error") ? "error" : estados.Contains("advertencia") ? "advertencia" : "ok";
        return Ok(new { success = true, data = new { estado, revisado_en = DateTime.UtcNow, chequeos, sincronizaciones } });
    }

    /// <summary>Envía ahora el reporte diario (el mismo que llega cada mañana) a los destinatarios.</summary>
    [HttpPost("reporte-diario")]
    public async Task<IActionResult> EnviarReporte([FromServices] ReporteDiario reporte, CancellationToken ct)
    {
        try
        {
            var para = await reporte.EnviarAsync(ct);
            return para.Count == 0
                ? BadRequest(new { success = false, message = "No se pudo enviar: revisa la configuración del correo y que haya administradores con correo." })
                : Ok(new { success = true, message = $"Reporte enviado a {string.Join(", ", para)}." });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Falló el envío manual del reporte diario");
            return StatusCode(StatusCodes.Status502BadGateway, new { success = false, message = $"No se pudo enviar: {e.Message}" });
        }
    }

    /// <summary>Envía un correo de prueba a quien lo pide, para comprobar la configuración del envío.</summary>
    [HttpPost("probar-correo")]
    public async Task<IActionResult> ProbarCorreo([FromServices] IEnvioCorreo envio, [FromServices] IOptions<OpcionesCorreo> opciones,
        CancellationToken ct)
    {
        if (!envio.Configurado)
            return BadRequest(new { success = false, message = "El envío de correos no está configurado (Correo:Graph o Correo:Host)." });
        var email = await db.Users.Where(u => u.Id == User.UserId()).Select(u => u.Email).FirstAsync(ct);

        var o = opciones.Value;
        var mensaje = new MimeMessage();
        mensaje.From.Add(new MailboxAddress(o.RemitenteNombre, o.RemitenteEfectivo));
        mensaje.To.Add(MailboxAddress.Parse(email));
        mensaje.Subject = "[Inspecciones SST] Correo de prueba";
        mensaje.Body = new BodyBuilder
        {
            HtmlBody = "<p style=\"font-family:Arial,sans-serif\">Si recibes este correo, las notificaciones de "
                + "<b>Inspecciones SST</b> se están enviando bien.</p>"
                + $"<p style=\"font-family:Arial,sans-serif;color:#666\">Enviado {(o.Graph.Configurado ? "por Microsoft Graph" : "por SMTP")} desde {o.RemitenteEfectivo}.</p>",
        }.ToMessageBody();

        try
        {
            await envio.EnviarAsync(mensaje, ct);
            return Ok(new { success = true, message = $"Correo de prueba enviado a {email}." });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Falló el correo de prueba");
            return StatusCode(StatusCodes.Status502BadGateway, new { success = false, message = $"No se pudo enviar: {e.Message}" });
        }
    }
}

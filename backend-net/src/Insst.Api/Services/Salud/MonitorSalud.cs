using System.Collections.Concurrent;
using System.Net;
using Insst.Api.Controllers;
using Insst.Api.Data;
using Insst.Api.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Insst.Api.Services.Salud;

/// <summary>
/// Revisa la salud cada <see cref="OpcionesSalud.HorasEntreRevisiones"/> horas. Cada problema queda
/// en el registro de la app (visor de eventos del servidor) y se avisa por correo a los
/// administradores, como máximo una vez al día por problema. Si lo que falla es el propio envío de
/// correos, el aviso queda en el registro y en el panel de salud de la app.
/// </summary>
public class MonitorSalud(IServiceScopeFactory scopes, IOptions<OpcionesSalud> opciones, ILogger<MonitorSalud> log) : BackgroundService
{
    private readonly ConcurrentDictionary<string, (string Estado, DateTime Enviado)> _avisados = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var horas = opciones.Value.HorasEntreRevisiones;
        if (horas <= 0) return;
        try { await Task.Delay(TimeSpan.FromMinutes(2), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try { await RevisarYAvisarAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Error al revisar la salud de la app"); }
            try { await Task.Delay(TimeSpan.FromHours(horas), ct); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Revisa y, si hay problemas nuevos, avisa. Devuelve los avisos enviados. Público para las pruebas.</summary>
    public async Task<IReadOnlyList<ChequeoSalud>> RevisarYAvisarAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var chequeos = await scope.ServiceProvider.GetRequiredService<RevisionSalud>().RevisarAsync(ct);

        foreach (var c in chequeos)
        {
            if (c.estado == "error") log.LogError("Salud: {Nombre}: {Detalle}", c.nombre, c.detalle);
            else if (c.estado == "advertencia") log.LogWarning("Salud: {Nombre}: {Detalle}", c.nombre, c.detalle);
            else if (_avisados.TryRemove(c.clave, out _)) log.LogInformation("Salud: {Nombre} volvió a estar bien", c.nombre);
        }

        var espera = TimeSpan.FromHours(Math.Max(1, opciones.Value.HorasEntreAvisosIguales));
        var nuevos = chequeos.Where(c => c.HayProblema
            && !(_avisados.TryGetValue(c.clave, out var a) && a.Estado == c.estado && DateTime.UtcNow - a.Enviado < espera)).ToList();
        if (nuevos.Count == 0) return [];

        var envio = scope.ServiceProvider.GetRequiredService<IEnvioCorreo>();
        if (!envio.Configurado)
        {
            log.LogWarning("Salud: hay {Cantidad} problemas pero el correo no está configurado; ver el panel de salud", nuevos.Count);
            return [];
        }

        var destinatarios = await DestinatariosAsync(scope.ServiceProvider, ct);
        if (destinatarios.Count == 0)
        {
            log.LogWarning("Salud: no hay a quién avisar (Salud:Destinatarios vacío y ningún administrador activo con correo)");
            return [];
        }

        try
        {
            var correo = scope.ServiceProvider.GetRequiredService<IOptions<OpcionesCorreo>>().Value;
            var mensaje = Mensaje(nuevos, chequeos, destinatarios, correo);
            await envio.EnviarAsync(mensaje, ct);
            foreach (var c in nuevos) _avisados[c.clave] = (c.estado, DateTime.UtcNow);
            log.LogInformation("Salud: aviso enviado a {Cantidad} destinatarios", destinatarios.Count);
            return nuevos;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Salud: no se pudo enviar el aviso por correo");
            return [];
        }
    }

    private async Task<List<string>> DestinatariosAsync(IServiceProvider servicios, CancellationToken ct)
    {
        var configurados = opciones.Value.Destinatarios.Where(d => !string.IsNullOrWhiteSpace(d)).ToList();
        if (configurados.Count > 0) return configurados;
        var db = servicios.GetRequiredService<AppDbContext>();
        return await db.Users.Where(u => u.Activo && u.UserRoles.Any(r => r.Role!.Name == Privilegios.RolAdministrador))
            .Select(u => u.Email).Where(e => e != "").Distinct().ToListAsync(ct);
    }

    private static MimeMessage Mensaje(List<ChequeoSalud> nuevos, IReadOnlyList<ChequeoSalud> todos, List<string> para, OpcionesCorreo correo)
    {
        var hayError = nuevos.Any(c => c.estado == "error");
        var mensaje = new MimeMessage();
        mensaje.From.Add(new MailboxAddress(correo.RemitenteNombre, correo.RemitenteEfectivo));
        foreach (var d in para) mensaje.To.Add(MailboxAddress.Parse(d));
        mensaje.Subject = hayError
            ? $"[Inspecciones SST] Problema: {string.Join(", ", nuevos.Select(c => c.nombre))}"
            : $"[Inspecciones SST] Aviso: {string.Join(", ", nuevos.Select(c => c.nombre))}";

        string Fila(ChequeoSalud c)
        {
            var color = c.estado switch { "error" => "#c62828", "advertencia" => "#b26a00", "ok" => "#2e7d32", _ => "#666" };
            var texto = c.estado switch { "error" => "Error", "advertencia" => "Atención", "ok" => "Bien", _ => "Sin configurar" };
            return $"<tr><td style=\"padding:6px 10px;border-bottom:1px solid #eee\">{WebUtility.HtmlEncode(c.nombre)}</td>"
                + $"<td style=\"padding:6px 10px;border-bottom:1px solid #eee;color:{color};font-weight:600\">{texto}</td>"
                + $"<td style=\"padding:6px 10px;border-bottom:1px solid #eee\">{WebUtility.HtmlEncode(c.detalle)}</td></tr>";
        }

        var html = "<div style=\"font-family:Arial,sans-serif;font-size:14px;color:#222\">"
            + "<p>El monitoreo de <b>Inspecciones SST</b> encontró lo siguiente:</p>"
            + "<table style=\"border-collapse:collapse\">" + string.Concat(nuevos.Select(Fila)) + "</table>"
            + "<p style=\"margin-top:18px\">Estado de todas las revisiones:</p>"
            + "<table style=\"border-collapse:collapse\">" + string.Concat(todos.Select(Fila)) + "</table>"
            + "<p style=\"color:#666;margin-top:18px\">El detalle también está en la app (Inicio, panel \"Salud del sistema\") y en el visor de eventos del servidor. "
            + "Este aviso se repite como máximo una vez al día mientras el problema siga.</p></div>";
        mensaje.Body = new BodyBuilder { HtmlBody = html }.ToMessageBody();
        return mensaje;
    }
}

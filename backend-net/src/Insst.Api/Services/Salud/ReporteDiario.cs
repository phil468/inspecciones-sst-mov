using System.Globalization;
using System.Net;
using Insst.Api.Controllers;
using Insst.Api.Data;
using Insst.Api.Services.Directorio;
using Insst.Api.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Insst.Api.Services.Salud;

/// <summary>
/// Envía cada día, a la hora de Lima configurada (Salud:HoraReporteDiario), un correo a los
/// administradores con lo que hicieron las sincronizaciones de las últimas 24 horas (sedes y áreas,
/// cesados) y el estado de todas las revisiones de salud. Se envía aunque todo esté bien, para que
/// la falta del correo también sea una señal.
/// </summary>
public class ReporteDiario(
    IServiceScopeFactory scopes, RegistroTareas registro, DirectorioPersonal directorio,
    IOptions<OpcionesSalud> opciones, IOptions<OpcionesDirectorio> opcionesDirectorio, ILogger<ReporteDiario> log) : BackgroundService
{
    public record Fila(string Tarea, string Estado, string Detalle);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var hora = opciones.Value.HoraReporteDiario;
        if (hora is < 0 or > 23) return;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(HastaLaProxima(DateTime.UtcNow, hora), ct); }
            catch (OperationCanceledException) { return; }
            try { await EnviarAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "No se pudo enviar el reporte diario"); }
        }
    }

    /// <summary>Tiempo hasta la próxima vez que en Lima sean las <paramref name="hora"/>:00.</summary>
    public static TimeSpan HastaLaProxima(DateTime ahoraUtc, int hora)
    {
        var lima = EstadosHallazgo.Lima(ahoraUtc);
        var proxima = lima.Date.AddHours(hora);
        if (proxima <= lima) proxima = proxima.AddDays(1);
        return proxima - lima;
    }

    /// <summary>Estado de cada sincronización en las últimas 24 horas.</summary>
    public IReadOnlyList<Fila> Sincronizaciones(DateTime ahoraUtc)
    {
        var desde = ahoraUtc.AddHours(-24);
        var corridas = registro.Desde(desde);
        var reinicio = registro.ArrancoEn > desde;
        var filas = new List<Fila>();
        foreach (var tarea in RegistroTareas.Diarias)
        {
            var od = opcionesDirectorio.Value;
            var activa = directorio.Configurado && tarea switch
            {
                RegistroTareas.SedesYAreas => od.HorasEntreImportaciones > 0,
                RegistroTareas.InspectoresPorArea => od.HorasEntreImportaciones > 0 && od.AreasInspectoras.Length > 0,
                _ => od.MinutosEntreCesados > 0,
            };
            if (!activa)
            {
                filas.Add(new(tarea, "sin_configurar", directorio.Configurado ? "Tarea apagada en la configuración." : "Directorio sin configurar."));
                continue;
            }

            var deLaTarea = corridas.Where(c => c.Tarea == tarea).ToList();
            if (deLaTarea.Count == 0)
            {
                filas.Add(new(tarea, reinicio ? "advertencia" : "error", reinicio
                    ? $"Aún no corre desde que la app se reinició ({Hora(registro.ArrancoEn)})."
                    : "No corrió en las últimas 24 horas."));
                continue;
            }

            var fallas = deLaTarea.Count(c => !c.Ok);
            var ultima = deLaTarea[^1];
            var estado = ultima.Ok ? (fallas == 0 ? "ok" : "advertencia") : "error";
            var detalle = $"{deLaTarea.Count} corrida(s)" + (fallas > 0 ? $", {fallas} con error" : "")
                + $". Última: {Hora(ultima.Cuando)}{(ultima.Manual ? " (a mano)" : "")}, {(ultima.Ok ? "bien" : "falló")}: {ultima.Detalle}";
            if (ultima.Ok && fallas > 0 && deLaTarea.LastOrDefault(c => !c.Ok) is { } error)
                detalle += $" Último error ({Hora(error.Cuando)}): {error.Detalle}";
            filas.Add(new(tarea, estado, detalle));
        }
        return filas;
    }

    /// <summary>Arma y envía el reporte. Devuelve a quién se envió (vacío si no se pudo).</summary>
    public async Task<IReadOnlyList<string>> EnviarAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var servicios = scope.ServiceProvider;
        var envio = servicios.GetRequiredService<IEnvioCorreo>();
        if (!envio.Configurado)
        {
            log.LogWarning("Reporte diario: el envío de correos no está configurado");
            return [];
        }
        var para = await DestinatariosAsync(servicios, ct);
        if (para.Count == 0)
        {
            log.LogWarning("Reporte diario: no hay a quién enviarlo (sin responsables del sistema, Salud:Destinatarios vacío y ningún administrador con correo)");
            return [];
        }

        var ahora = DateTime.UtcNow;
        var sincronizaciones = Sincronizaciones(ahora);
        var salud = await servicios.GetRequiredService<RevisionSalud>().RevisarAsync(ct);
        var correo = servicios.GetRequiredService<IOptions<OpcionesCorreo>>().Value;
        await envio.EnviarAsync(Mensaje(ahora, sincronizaciones, salud, para, correo), ct);
        log.LogInformation("Reporte diario enviado a {Cantidad} destinatario(s)", para.Count);
        return para;
    }

    private Task<List<string>> DestinatariosAsync(IServiceProvider servicios, CancellationToken ct) =>
        Destinatarios.ObtenerAsync(servicios.GetRequiredService<AppDbContext>(), opciones.Value, ct);

    private static string Hora(DateTime utc) =>
        EstadosHallazgo.Lima(utc).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);

    private MimeMessage Mensaje(DateTime ahora, IReadOnlyList<Fila> sincronizaciones, IReadOnlyList<ChequeoSalud> salud,
        List<string> para, OpcionesCorreo correo)
    {
        var estados = sincronizaciones.Select(s => s.Estado).Concat(salud.Select(c => c.estado)).ToList();
        var resumen = estados.Contains("error") ? "con errores" : estados.Contains("advertencia") ? "con avisos" : "todo bien";

        var mensaje = new MimeMessage();
        mensaje.From.Add(new MailboxAddress(correo.RemitenteNombre, correo.RemitenteEfectivo));
        foreach (var d in para) mensaje.To.Add(MailboxAddress.Parse(d));
        mensaje.Subject = $"[Inspecciones SST] Reporte diario {EstadosHallazgo.Lima(ahora):dd/MM/yyyy}: {resumen}";

        static string Celda(string texto, string estilo = "") =>
            $"<td style=\"padding:6px 10px;border-bottom:1px solid #eee;vertical-align:top;{estilo}\">{texto}</td>";
        static string Estado(string estado)
        {
            var color = estado switch { "error" => "#c62828", "advertencia" => "#b26a00", "ok" => "#2e7d32", _ => "#666" };
            var texto = estado switch { "error" => "Error", "advertencia" => "Atención", "ok" => "Bien", _ => "Sin configurar" };
            return Celda(texto, $"color:{color};font-weight:600;white-space:nowrap");
        }
        string Tabla(IEnumerable<(string Nombre, string Estado, string Detalle)> filas) =>
            "<table style=\"border-collapse:collapse\">"
            + string.Concat(filas.Select(f => "<tr>" + Celda(WebUtility.HtmlEncode(f.Nombre)) + Estado(f.Estado)
                + Celda(WebUtility.HtmlEncode(f.Detalle)) + "</tr>"))
            + "</table>";

        var html = "<div style=\"font-family:Arial,sans-serif;font-size:14px;color:#222\">"
            + $"<p>Reporte diario de <b>Inspecciones SST</b> (últimas 24 horas, hora de Lima): <b>{resumen}</b>.</p>"
            + "<p style=\"margin-top:18px\"><b>Sincronizaciones</b></p>"
            + Tabla(sincronizaciones.Select(s => (s.Tarea, s.Estado, s.Detalle)))
            + "<p style=\"margin-top:18px\"><b>Revisiones de salud</b></p>"
            + Tabla(salud.Select(c => (c.nombre, c.estado, c.detalle)))
            + $"<p style=\"color:#666;margin-top:18px\">La app está en marcha desde el {Hora(registro.ArrancoEn)}. "
            + "El detalle también está en la app (Inicio, panel \"Salud del sistema\") y en el visor de eventos del servidor. "
            + "Este correo llega todos los días; si deja de llegar, la app o el envío de correos no están funcionando.</p></div>";
        mensaje.Body = new BodyBuilder { HtmlBody = html }.ToMessageBody();
        return mensaje;
    }
}

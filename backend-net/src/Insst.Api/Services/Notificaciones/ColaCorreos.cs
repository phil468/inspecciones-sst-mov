using System.Text.Json;
using System.Text.Json.Nodes;
using Insst.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Services.Notificaciones;

/// <summary>
/// Envía los correos que el <see cref="Notificador"/> dejó en notification_logs. Reemplaza al
/// job SendInspeccionNotificationEmailJob y a la cola de Laravel: la tabla es la cola, así
/// que un reinicio no pierde correos y no hace falta otro servicio.
/// </summary>
public class ColaCorreos(IServiceScopeFactory scopes, IOptions<OpcionesNotificaciones> opciones,
    ILogger<ColaCorreos> log) : BackgroundService
{
    /// <summary>Tiempo que un correo queda reservado mientras se envía. Si la API se cae, después se reintenta.</summary>
    private static readonly TimeSpan Reserva = TimeSpan.FromMinutes(10);

    private static readonly string[] EstadosEnCola = ["queued", "retrying", "sending"];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var op = opciones.Value;
        if (!op.ColaActiva) return;

        using (var scope = scopes.CreateScope())
        {
            if (!scope.ServiceProvider.GetRequiredService<IEnvioCorreo>().Configurado)
            {
                log.LogWarning("Correo sin configurar (sección {Seccion}): los avisos quedan en cola sin enviarse", OpcionesCorreo.Seccion);
                return;
            }
        }

        var intervalo = TimeSpan.FromSeconds(Math.Max(1, op.IntervaloColaSegundos));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ProcesarAsync(ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Error al procesar la cola de correos");
            }
            try { await Task.Delay(intervalo, ct); } catch (OperationCanceledException) { }
        }
    }

    /// <summary>Envía los correos cuyo turno ya llegó. Devuelve cuántos procesó. Público para las pruebas.</summary>
    public async Task<int> ProcesarAsync(CancellationToken ct)
    {
        var op = opciones.Value;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ahora = DateTime.UtcNow;

        // Un correo que agotó sus intentos mientras estaba reservado ya no se reintenta.
        await db.NotificationLogs
            .Where(l => l.Canal == "email" && l.Estado == "sending" && l.ProximoIntentoAt <= ahora && l.Intentos >= op.MaxIntentos)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Estado, "error")
                .SetProperty(l => l.Motivo, "Se interrumpió el envío y se agotaron los intentos")
                .SetProperty(l => l.ProximoIntentoAt, (DateTime?)null)
                .SetProperty(l => l.UpdatedAt, ahora), ct);

        var pendientes = await db.NotificationLogs.AsNoTracking()
            .Where(l => l.Canal == "email" && EstadosEnCola.Contains(l.Estado)
                && l.ProximoIntentoAt != null && l.ProximoIntentoAt <= ahora && l.Intentos < op.MaxIntentos)
            .OrderBy(l => l.ProximoIntentoAt).Select(l => l.Id).Take(20).ToListAsync(ct);

        var procesados = 0;
        foreach (var id in pendientes)
        {
            // Reserva atómica: si otra instancia de la API ya lo tomó, no se envía dos veces.
            var momento = DateTime.UtcNow;
            var tomado = await db.NotificationLogs
                .Where(l => l.Id == id && EstadosEnCola.Contains(l.Estado) && l.ProximoIntentoAt <= momento && l.Intentos < op.MaxIntentos)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(l => l.Estado, "sending")
                    .SetProperty(l => l.Intentos, l => l.Intentos + 1)
                    .SetProperty(l => l.ProximoIntentoAt, momento.Add(Reserva))
                    .SetProperty(l => l.UpdatedAt, momento), ct);
            if (tomado == 1)
            {
                await EnviarUnoAsync(scope.ServiceProvider, id, ct);
                procesados++;
            }
        }
        return procesados;
    }

    /// <summary>Fallo que no se arregla reintentando: el correo se marca sin más intentos.</summary>
    private sealed class FalloDefinitivo(string mensaje, string estado = "error") : Exception(mensaje)
    {
        public string Estado { get; } = estado;
    }

    private static async Task<MimeKit.MimeMessage> MensajeInspeccionAsync(AppDbContext db, Models.NotificationLog registro,
        JsonObject detalles, OpcionesNotificaciones op, OpcionesCorreo opCorreo, CancellationToken ct)
    {
        var datos = detalles.Deserialize<DatosCorreo>(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })
            ?? throw new FalloDefinitivo("Faltan los datos del correo");

        var inspeccion = await db.Inspecciones.AsNoTracking().Where(i => i.Id == registro.InspeccionId)
            .Select(i => new InspeccionCorreo(i.Id, i.Empresa == null ? null : i.Empresa.Name,
                db.Fundos.Where(f => f.Id == i.FundoId).Select(f => f.Nombre).FirstOrDefault() ?? i.SedeOtro,
                i.Area == null ? null : i.Area.Name, i.FechaHoraInspeccion, i.TipoInspeccion))
            .FirstOrDefaultAsync(ct)
            ?? throw new FalloDefinitivo("La inspección ya no existe o fue eliminada", "omitted");

        var persona = await db.Personal.AsNoTracking().Where(p => p.Id == registro.PersonalId)
            .Select(p => new { p.CorreoEmpresa, Persona = new PersonaCorreo(p.Nombres, p.ApellidoPaterno) })
            .FirstOrDefaultAsync(ct);
        // El destino se decidió al encolar (correo de su usuario o de su ficha); los registros
        // anteriores a ese cambio usan el correo de la ficha.
        var destino = !string.IsNullOrWhiteSpace(registro.Correo) ? registro.Correo : persona?.CorreoEmpresa;
        if (persona is null || string.IsNullOrWhiteSpace(destino))
            throw new FalloDefinitivo("Personal sin correo configurado");

        var resultados = await db.ResultadosInspeccion.AsNoTracking()
            .Where(r => datos.ResultadoIds.Contains(r.Id) && r.InspeccionId == inspeccion.Id).OrderBy(r => r.Id)
            .Select(r => new ResultadoCorreo(r.Estado, r.Descripcion, r.NivelRiesgo, r.AccionTomar,
                r.Responsable == null ? null : new PersonaCorreo(r.Responsable.Nombres, r.Responsable.ApellidoPaterno),
                r.FechaLimite, r.FotoFinalEstado, r.FotoFinalComentario))
            .ToListAsync(ct);
        if (resultados.Count == 0)
            throw new FalloDefinitivo("No se encontraron resultados para enviar en notificación", "omitted");

        return PlantillaCorreo.Crear(destino, datos.Tipo, persona.Persona, inspeccion,
            resultados, datos.Roles, op.FrontendUrl, opCorreo.RemitenteEfectivo, opCorreo.RemitenteNombre);
    }

    private async Task EnviarUnoAsync(IServiceProvider servicios, long id, CancellationToken ct)
    {
        var db = servicios.GetRequiredService<AppDbContext>();
        var correo = servicios.GetRequiredService<IEnvioCorreo>();
        var opCorreo = servicios.GetRequiredService<IOptions<OpcionesCorreo>>().Value;
        var op = opciones.Value;

        var registro = await db.NotificationLogs.FirstAsync(l => l.Id == id, ct);
        var detalles = (registro.Detalles is null ? null : JsonNode.Parse(registro.Detalles) as JsonObject) ?? [];

        try
        {
            var mensaje = CorreosBotiquin.EsDeBotiquin((string?)detalles["tipo"])
                ? await CorreosBotiquin.MensajeAsync(db, registro, detalles, op.FrontendUrl, opCorreo, ct)
                    ?? throw new FalloDefinitivo("La inspección de botiquín ya no existe", "omitted")
                : await MensajeInspeccionAsync(db, registro, detalles, op, opCorreo, ct);
            await correo.EnviarAsync(mensaje, ct);

            registro.Estado = "sent";
            registro.EnviadoAt = DateTime.UtcNow;
            registro.Motivo = null;
            registro.ProximoIntentoAt = null;
            detalles["sent_at"] = Fechas.IsoOffset(DateTime.UtcNow);
            detalles["attempts"] = registro.Intentos;
            log.LogInformation("Notificación {Id} enviada por correo (intento {Intento})", id, registro.Intentos);
        }
        catch (FalloDefinitivo e)
        {
            registro.Estado = e.Estado;
            registro.Motivo = e.Message;
            registro.ProximoIntentoAt = null;
            detalles["failed_at"] = Fechas.IsoOffset(DateTime.UtcNow);
            detalles["attempts"] = registro.Intentos;
            log.LogWarning("Notificación {Id} sin enviar: {Motivo}", id, e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            var agotado = registro.Intentos >= op.MaxIntentos;
            registro.Estado = agotado ? "error" : "retrying";
            registro.Motivo = e.Message;
            var esperas = op.EsperaReintentosSegundos.Length > 0 ? op.EsperaReintentosSegundos : [60];
            var espera = esperas[Math.Min(registro.Intentos - 1, esperas.Length - 1)];
            registro.ProximoIntentoAt = agotado ? null : DateTime.UtcNow.AddSeconds(espera);
            detalles[agotado ? "failed_at" : "last_error_at"] = Fechas.IsoOffset(DateTime.UtcNow);
            detalles["attempts"] = registro.Intentos;
            log.LogWarning(e, "Falló el intento {Intento} de la notificación {Id}", registro.Intentos, id);
        }

        registro.Detalles = detalles.ToJsonString();
        // El envío ya ocurrió: este guardado no debe cancelarse a medias si la API se está deteniendo.
        await db.SaveChangesAsync(CancellationToken.None);
    }
}

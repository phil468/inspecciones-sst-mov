using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Services;

/// <summary>Resumen de lo encolado, con la forma de NotificationService de Laravel (sin el correo del destinatario).</summary>
public record ResumenNotificacion(int Enviadas, List<DetalleNotificacion> Detalles);

public record DetalleNotificacion(long PersonalId, string Tipo, int ResultadosCount, string Estado, int DelaySeconds);

/// <summary>Avisos por correo y push a las personas vinculadas a una inspección.</summary>
public interface INotificador
{
    /// <summary>
    /// Botón "Enviar notificaciones": avisa a todos los vinculados a los hallazgos. Omite a quien
    /// tenga una foto final "pendiente" de revisar.
    /// </summary>
    Task<ResumenNotificacion> NotificarInspeccionAsync(long inspeccionId, CancellationToken ct);

    /// <summary>
    /// Después de validar una foto final: avisa solo a esas personas, y omite a quien tenga
    /// algún hallazgo con la foto final pendiente o aún sin subir.
    /// </summary>
    Task<ResumenNotificacion> NotificarPersonasAsync(long inspeccionId, IReadOnlyCollection<long> personalIds, CancellationToken ct);
}

/// <summary>
/// Equivale a NotificationService de Laravel. El correo no se envía aquí: queda en
/// notification_logs con estado "queued" y lo envía <see cref="ColaCorreos"/>, separado
/// unos segundos por destinatario. El push se intenta en el momento.
/// </summary>
public class Notificador(AppDbContext db, IEnvioPush push, IOptions<OpcionesNotificaciones> opciones,
    ILogger<Notificador> log) : INotificador
{
    private static readonly HashSet<string> EstadosCerrados = ["Cerrado", "Ejecutado", "Cumplimiento", "Buena Práctica"];
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public Task<ResumenNotificacion> NotificarInspeccionAsync(long inspeccionId, CancellationToken ct) =>
        NotificarAsync(inspeccionId, null, ct);

    public Task<ResumenNotificacion> NotificarPersonasAsync(long inspeccionId, IReadOnlyCollection<long> personalIds, CancellationToken ct) =>
        NotificarAsync(inspeccionId, personalIds, ct);

    private sealed record Hallazgo(long Id, string Estado, string? FotoFinalEstado);

    private sealed class Grupo
    {
        public List<Hallazgo> Resultados { get; } = [];
        public List<string> Roles { get; } = [];

        public void Agregar(Hallazgo r, string rol)
        {
            if (Resultados.All(x => x.Id != r.Id)) Resultados.Add(r);
            if (!Roles.Contains(rol)) Roles.Add(rol);
        }
    }

    private async Task<ResumenNotificacion> NotificarAsync(long inspeccionId, IReadOnlyCollection<long>? soloPersonas, CancellationToken ct)
    {
        var resumen = new ResumenNotificacion(0, []);
        var empresa = await db.Inspecciones.Where(i => i.Id == inspeccionId)
            .Select(i => i.Empresa == null ? null : i.Empresa.Name).FirstOrDefaultAsync(ct);

        var resultados = await db.ResultadosInspeccion.AsNoTracking()
            .Where(r => r.InspeccionId == inspeccionId).OrderBy(r => r.Id)
            .Select(r => new
            {
                Hallazgo = new Hallazgo(r.Id, r.Estado, r.FotoFinalEstado),
                r.ResponsableId,
                Visores = r.Visores.OrderBy(v => v.Id).Select(v => v.PersonalId).ToList(),
                Levantamiento = r.ResponsablesLevantamiento.OrderBy(v => v.Id).Select(v => v.PersonalId).ToList(),
            })
            .ToListAsync(ct);

        // Mismo orden que Laravel: por hallazgo, primero el responsable, luego visores y levantamiento.
        var grupos = new Dictionary<long, Grupo>();
        void Agregar(long personalId, Hallazgo r, string rol)
        {
            if (!grupos.TryGetValue(personalId, out var g)) grupos[personalId] = g = new Grupo();
            g.Agregar(r, rol);
        }
        foreach (var r in resultados)
        {
            if (r.ResponsableId is { } resp) Agregar(resp, r.Hallazgo, "responsable");
            foreach (var v in r.Visores) Agregar(v, r.Hallazgo, "visor");
            foreach (var v in r.Levantamiento) Agregar(v, r.Hallazgo, "responsable_levantamiento");
        }

        var ids = grupos.Keys.Where(id => soloPersonas is null || soloPersonas.Contains(id)).ToList();
        var correos = await db.Personal.AsNoTracking().Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.CorreoEmpresa, ct);
        var usuarios = await db.Users.AsNoTracking().Where(u => u.PersonalId != null && ids.Contains(u.PersonalId.Value) && u.Activo)
            .GroupBy(u => u.PersonalId!.Value).Select(g => new { PersonalId = g.Key, UserId = g.Min(u => u.Id) })
            .ToDictionaryAsync(x => x.PersonalId, x => x.UserId, ct);

        var op = opciones.Value;
        var ahora = DateTime.UtcNow;
        var indice = 0;

        foreach (var personalId in ids)
        {
            if (!correos.TryGetValue(personalId, out var correo) || string.IsNullOrWhiteSpace(correo)) continue;
            var grupo = grupos[personalId];
            var tipo = grupo.Resultados.All(r => EstadosCerrados.Contains(r.Estado))
                ? PlantillaCorreo.Felicitaciones : PlantillaCorreo.Pendientes;

            try
            {
                var pendiente = grupo.Resultados.Any(r => soloPersonas is null
                    ? string.Equals(r.FotoFinalEstado, "pendiente", StringComparison.OrdinalIgnoreCase)
                    : string.IsNullOrEmpty(r.FotoFinalEstado) || string.Equals(r.FotoFinalEstado, "pendiente", StringComparison.OrdinalIgnoreCase));
                if (pendiente)
                {
                    db.NotificationLogs.Add(new NotificationLog
                    {
                        InspeccionId = inspeccionId, PersonalId = personalId, Canal = "email", Estado = "omitted",
                        Motivo = "Existen resultados con foto_final_estado pendiente",
                        Detalles = JsonSerializer.Serialize(new
                        {
                            resultados = grupo.Resultados.Select(r => new { id = r.Id, foto_final_estado = r.FotoFinalEstado }),
                        }),
                        ResultadosCount = grupo.Resultados.Count,
                    });
                    continue;
                }

                var demora = indice++ * Math.Max(0, op.SeparacionSegundos);
                db.NotificationLogs.Add(new NotificationLog
                {
                    InspeccionId = inspeccionId, PersonalId = personalId, Canal = "email", Estado = "queued",
                    Detalles = JsonSerializer.Serialize(new DatosCorreo(tipo, demora, Fechas.IsoOffset(ahora),
                        grupo.Resultados.Select(r => r.Id).ToList(), grupo.Roles), Json),
                    ResultadosCount = grupo.Resultados.Count,
                    ProximoIntentoAt = ahora.AddSeconds(demora),
                });
                resumen.Detalles.Add(new DetalleNotificacion(personalId, tipo, grupo.Resultados.Count, "queued", demora));

                if (usuarios.TryGetValue(personalId, out var userId))
                {
                    var titulo = tipo == PlantillaCorreo.Felicitaciones ? "✓ Inspección Completada" : "⚠ Hallazgos Pendientes";
                    var envio = await push.EnviarAUsuarioAsync(userId, titulo,
                        $"Tienes {grupo.Resultados.Count} hallazgo(s) en {empresa}",
                        new Dictionary<string, string>
                        {
                            ["type"] = "inspeccion",
                            ["inspeccion_id"] = inspeccionId.ToString(),
                            ["notification_type"] = tipo,
                        }, ct);
                    var exito = envio.Any(x => x.Success);
                    db.NotificationLogs.Add(new NotificationLog
                    {
                        InspeccionId = inspeccionId, PersonalId = personalId, Canal = "push",
                        Estado = exito ? "sent" : "error",
                        Motivo = exito ? null : "No se pudo enviar push o sin tokens activos",
                        Detalles = JsonSerializer.Serialize(new { push_result = envio }, Json),
                        ResultadosCount = grupo.Resultados.Count,
                    });
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Error al preparar la notificación del personal {PersonalId}", personalId);
                db.NotificationLogs.Add(new NotificationLog
                {
                    InspeccionId = inspeccionId, PersonalId = personalId, Canal = "email", Estado = "error",
                    Motivo = e.Message, ResultadosCount = grupo.Resultados.Count,
                });
            }
        }

        await db.SaveChangesAsync(ct);
        return resumen with { Enviadas = resumen.Detalles.Count };
    }
}

/// <summary>Lo que necesita la cola para armar el correo; va en notification_logs.detalles.</summary>
public record DatosCorreo(string Tipo, int DelaySeconds, string QueuedAt, List<long> ResultadoIds, List<string> Roles);

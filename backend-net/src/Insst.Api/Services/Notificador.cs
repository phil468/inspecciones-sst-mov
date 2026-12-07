using System.Text.Json;
using Insst.Api.Auth;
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

    /// <summary>
    /// Después de pasarle los pendientes de otra persona: avisa solo al nuevo responsable con el correo
    /// «Hallazgos pendientes». Como el botón «Enviar notificaciones», solo lo omite si tiene una foto
    /// final pendiente de revisar (los hallazgos abiertos aún no tienen foto final).
    /// </summary>
    Task<ResumenNotificacion> NotificarTraspasoAsync(long inspeccionId, long personalId, CancellationToken ct);
}

/// <summary>
/// Equivale a NotificationService de Laravel. El correo no se envía aquí: queda en
/// notification_logs con estado "queued" y lo envía <see cref="ColaCorreos"/>, separado
/// unos segundos por destinatario. El push se intenta en el momento.
/// </summary>
public class Notificador(AppDbContext db, IEnvioPush push, IOptions<OpcionesNotificaciones> opciones,
    ILogger<Notificador> log, IHttpContextAccessor? http = null) : INotificador
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public Task<ResumenNotificacion> NotificarInspeccionAsync(long inspeccionId, CancellationToken ct) =>
        NotificarAsync(inspeccionId, null, ct);

    public Task<ResumenNotificacion> NotificarPersonasAsync(long inspeccionId, IReadOnlyCollection<long> personalIds, CancellationToken ct) =>
        NotificarAsync(inspeccionId, personalIds, ct);

    public Task<ResumenNotificacion> NotificarTraspasoAsync(long inspeccionId, long personalId, CancellationToken ct) =>
        NotificarAsync(inspeccionId, [personalId], ct, traspaso: true);

    private static string? Corto(string? texto, int max = 255) =>
        string.IsNullOrWhiteSpace(texto) ? null : texto.Length > max ? texto[..max] : texto;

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

    private async Task<ResumenNotificacion> NotificarAsync(long inspeccionId, IReadOnlyCollection<long>? soloPersonas, CancellationToken ct,
        bool traspaso = false)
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
            })
            .ToListAsync(ct);

        // Solo el responsable de cada hallazgo recibe avisos (ya no hay visores ni responsables de levantamiento).
        var grupos = new Dictionary<long, Grupo>();
        void Agregar(long personalId, Hallazgo r, string rol)
        {
            if (!grupos.TryGetValue(personalId, out var g)) grupos[personalId] = g = new Grupo();
            g.Agregar(r, rol);
        }
        foreach (var r in resultados)
        {
            if (r.ResponsableId is { } resp) Agregar(resp, r.Hallazgo, "responsable");
        }

        var ids = grupos.Keys.Where(id => soloPersonas is null || soloPersonas.Contains(id)).ToList();
        // El aviso va al correo de su usuario (con su nombre); sin usuario activo, al correo de la ficha.
        var fichas = await db.Personal.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.CorreoEmpresa, Cargo = p.Cargo == null ? null : p.Cargo.Name })
            .ToDictionaryAsync(p => p.Id, ct);
        var cuentas = (await db.Users.AsNoTracking().Where(u => u.PersonalId != null && ids.Contains(u.PersonalId.Value) && u.Activo)
                .Select(u => new { u.Id, PersonalId = u.PersonalId!.Value, u.Email, u.Name }).ToListAsync(ct))
            .GroupBy(u => u.PersonalId).ToDictionary(g => g.Key, g => g.OrderBy(u => u.Id).First());
        var usuarios = cuentas.ToDictionary(c => c.Key, c => c.Value.Id);

        var actor = http?.HttpContext?.User;
        long? actorId = actor?.Identity?.IsAuthenticated == true ? actor.UserId() : null;
        var actorNombre = actorId is { } aid ? await db.Users.Where(u => u.Id == aid).Select(u => u.Name).FirstOrDefaultAsync(ct) : null;
        NotificationLog ConDestino(NotificationLog l, long personalId, string? correoDestino)
        {
            var ficha = fichas.GetValueOrDefault(personalId);
            var cuenta = cuentas.GetValueOrDefault(personalId);
            l.Destinatario = Corto(cuenta?.Name ?? ficha?.Name);
            l.Correo = Corto(correoDestino);
            l.Cargo = Corto(ficha?.Cargo);
            l.Rol = Corto(string.Join(", ", grupos[personalId].Roles), 100);
            l.EnviadoPorUserId = actorId;
            l.EnviadoPor = Corto(actorNombre);
            return l;
        }

        var op = opciones.Value;
        var ahora = DateTime.UtcNow;
        var indice = 0;

        foreach (var personalId in ids)
        {
            var grupo = grupos[personalId];
            var correo = cuentas.TryGetValue(personalId, out var c) ? c.Email : fichas.GetValueOrDefault(personalId)?.CorreoEmpresa;
            if (string.IsNullOrWhiteSpace(correo))
            {
                // Queda en el historial: así se ve quién no recibió el aviso y por qué.
                db.NotificationLogs.Add(ConDestino(new NotificationLog
                {
                    InspeccionId = inspeccionId, PersonalId = personalId, Canal = "email", Estado = "omitted",
                    Motivo = "Sin usuario ni correo: no recibe avisos", ResultadosCount = grupo.Resultados.Count,
                }, personalId, null));
                continue;
            }
            var tipo = grupo.Resultados.All(r => EstadosHallazgo.EsCerrado(r.Estado))
                ? PlantillaCorreo.Felicitaciones : PlantillaCorreo.Pendientes;

            try
            {
                var pendiente = grupo.Resultados.Any(r => soloPersonas is null || traspaso
                    ? string.Equals(r.FotoFinalEstado, "pendiente", StringComparison.OrdinalIgnoreCase)
                    : string.IsNullOrEmpty(r.FotoFinalEstado) || string.Equals(r.FotoFinalEstado, "pendiente", StringComparison.OrdinalIgnoreCase));
                if (pendiente)
                {
                    db.NotificationLogs.Add(ConDestino(new NotificationLog
                    {
                        InspeccionId = inspeccionId, PersonalId = personalId, Canal = "email", Estado = "omitted",
                        Motivo = "Tiene una foto final pendiente de revisar",
                        Detalles = JsonSerializer.Serialize(new
                        {
                            resultados = grupo.Resultados.Select(r => new { id = r.Id, foto_final_estado = r.FotoFinalEstado }),
                        }),
                        ResultadosCount = grupo.Resultados.Count,
                    }, personalId, correo));
                    continue;
                }

                var demora = indice++ * Math.Max(0, op.SeparacionSegundos);
                db.NotificationLogs.Add(ConDestino(new NotificationLog
                {
                    InspeccionId = inspeccionId, PersonalId = personalId, Canal = "email", Estado = "queued",
                    Detalles = JsonSerializer.Serialize(new DatosCorreo(tipo, demora, Fechas.IsoOffset(ahora),
                        grupo.Resultados.Select(r => r.Id).ToList(), grupo.Roles), Json),
                    ResultadosCount = grupo.Resultados.Count,
                    ProximoIntentoAt = ahora.AddSeconds(demora),
                }, personalId, correo));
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
                db.NotificationLogs.Add(ConDestino(new NotificationLog
                {
                    InspeccionId = inspeccionId, PersonalId = personalId, Canal = "email", Estado = "error",
                    Motivo = e.Message, ResultadosCount = grupo.Resultados.Count,
                }, personalId, correo));
            }
        }

        await db.SaveChangesAsync(ct);
        return resumen with { Enviadas = resumen.Detalles.Count };
    }
}

/// <summary>Lo que necesita la cola para armar el correo; va en notification_logs.detalles.</summary>
public record DatosCorreo(string Tipo, int DelaySeconds, string QueuedAt, List<long> ResultadoIds, List<string> Roles);

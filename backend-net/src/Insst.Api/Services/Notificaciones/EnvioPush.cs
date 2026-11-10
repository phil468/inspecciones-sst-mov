using Insst.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services.Notificaciones;

/// <summary>Resultado del envío a un dispositivo, con la forma que guardaba Laravel en notification_logs.</summary>
public record ResultadoPush(long TokenId, bool Success, string? Error = null);

public interface IEnvioPush
{
    Task<List<ResultadoPush>> EnviarAUsuarioAsync(long userId, string titulo, string cuerpo,
        IReadOnlyDictionary<string, string> datos, CancellationToken ct);
}

/// <summary>
/// Push pendiente de configurar. Laravel usaba la API antigua de FCM (fcm/send con clave de
/// servidor), que Google apagó en 2024, y la app aún no tiene un proyecto de Firebase
/// (google-services.json). Cuando exista, se implementa la API v1 de FCM con una cuenta de servicio.
/// Mientras tanto responde "sin éxito" por cada dispositivo, igual que Laravel sin FCM_SERVER_KEY.
/// </summary>
public class PushSinConfigurar(AppDbContext db, ILogger<PushSinConfigurar> log) : IEnvioPush
{
    public async Task<List<ResultadoPush>> EnviarAUsuarioAsync(long userId, string titulo, string cuerpo,
        IReadOnlyDictionary<string, string> datos, CancellationToken ct)
    {
        var tokens = await db.PushNotificationTokens.AsNoTracking()
            .Where(t => t.UserId == userId && t.Active).Select(t => t.Id).ToListAsync(ct);
        if (tokens.Count > 0)
            log.LogWarning("Push sin configurar: no se envió a {Cantidad} dispositivos del usuario {UserId}", tokens.Count, userId);
        return tokens.Select(id => new ResultadoPush(id, false, "Push sin configurar")).ToList();
    }
}

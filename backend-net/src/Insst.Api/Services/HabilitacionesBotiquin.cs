using Insst.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services;

/// <summary>Botiquines que una persona habilitada temporalmente puede inspeccionar hoy.</summary>
public record AlcanceBotiquines(bool Todos, HashSet<long> Ids, DateOnly Hasta)
{
    public bool Incluye(long botiquinId) => Todos || Ids.Contains(botiquinId);
}

/// <summary>
/// Habilitaciones temporales: permiten inspeccionar sin cambiar el rol de la persona. Se comprueban
/// en cada petición, así que vencen solas al pasar su fecha y se cortan en el acto al quitarlas.
/// </summary>
public static class HabilitacionesBotiquin
{
    public const string ClaveAlcance = "botiquines_alcance";

    public static async Task<AlcanceBotiquines?> DeUsuarioAsync(AppDbContext db, long userId, DateOnly hoy, CancellationToken ct)
    {
        var filas = await db.BotiquinHabilitaciones.AsNoTracking()
            .Where(h => h.RevocadaAt == null && h.Desde <= hoy && h.Hasta >= hoy && h.Personal!.Cesado == 0
                && db.Users.Any(u => u.Id == userId && u.PersonalId == h.PersonalId))
            .Select(h => new { h.BotiquinId, h.Hasta }).ToListAsync(ct);
        if (filas.Count == 0) return null;
        return new AlcanceBotiquines(filas.Any(f => f.BotiquinId == null),
            filas.Where(f => f.BotiquinId != null).Select(f => f.BotiquinId!.Value).ToHashSet(),
            filas.Max(f => f.Hasta));
    }

    /// <summary>Alcance de la petición actual; null si entra por permiso (ve todo).</summary>
    public static AlcanceBotiquines? Alcance(HttpContext http) => http.Items[ClaveAlcance] as AlcanceBotiquines;
}

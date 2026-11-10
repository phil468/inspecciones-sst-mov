using System.Security.Claims;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services;

/// <summary>Operaciones comunes sobre inspecciones que usan varios controladores.</summary>
public static class Inspecciones
{
    /// <summary>
    /// Registra un cambio para que los dispositivos lo descarguen: sube la versión y la fecha
    /// de servidor. Equivale a Inspeccion::marcarCambio() de Laravel.
    /// </summary>
    public static Task MarcarCambioAsync(AppDbContext db, long inspeccionId, CancellationToken ct) =>
        db.Inspecciones.IgnoreQueryFilters().Where(i => i.Id == inspeccionId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Version, i => i.Version + 1)
                .SetProperty(i => i.ServerUpdatedAt, DateTime.UtcNow), ct);

    public static Task<long?> PersonalIdAsync(AppDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        var userId = Auth.ClaimsPrincipalExtensions.UserId(user);
        return db.Users.Where(u => u.Id == userId).Select(u => u.PersonalId).FirstOrDefaultAsync(ct);
    }

    public static bool EsAdministrador(ClaimsPrincipal user) =>
        user.FindAll(ClaimTypes.Role).Any(r => string.Equals(r.Value, "Administrador", StringComparison.OrdinalIgnoreCase));

    public static async Task<bool> EsVisibleAsync(AppDbContext db, ClaimsPrincipal user, long inspeccionId, CancellationToken ct)
    {
        var personalId = await PersonalIdAsync(db, user, ct);
        return await VisibilidadInspecciones
            .Filtrar(db.Inspecciones.Where(i => i.Id == inspeccionId), user, Auth.ClaimsPrincipalExtensions.UserId(user), personalId)
            .AnyAsync(ct);
    }
}

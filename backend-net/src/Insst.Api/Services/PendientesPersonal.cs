using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services;

/// <summary>Resumen de lo que una persona tiene pendiente, para ofrecer pasarlo a su reemplazo.</summary>
public sealed record ResumenPendientes(long PersonalId, string? Nombre, int HallazgosAbiertos, int Inspecciones);

/// <summary>
/// Pendientes de una persona: hallazgos abiertos donde es la responsable. Cuando alguien deja el puesto,
/// su reemplazo recibe un usuario nuevo y no ve lo del anterior; estos pendientes se le pueden traspasar.
/// El historial cerrado queda a nombre de quien lo hizo.
/// </summary>
public static class PendientesPersonal
{
    private static IQueryable<ResultadoInspeccion> Abiertos(AppDbContext db, long personalId) =>
        db.ResultadosInspeccion.Where(r => r.ResponsableId == personalId && r.Estado == Valores.Abierto
            && r.Inspeccion != null && r.Inspeccion.DeletedAt == null);

    /// <summary>Null si no tiene hallazgos abiertos.</summary>
    public static async Task<ResumenPendientes?> ResumenAsync(AppDbContext db, long personalId, CancellationToken ct)
    {
        var abiertos = await Abiertos(db, personalId).Select(r => r.InspeccionId).ToListAsync(ct);
        if (abiertos.Count == 0) return null;
        var nombre = await db.Personal.IgnoreQueryFilters().Where(p => p.Id == personalId).Select(p => p.Name).FirstOrDefaultAsync(ct);
        return new ResumenPendientes(personalId, nombre, abiertos.Count, abiertos.Distinct().Count());
    }

    /// <summary>Respuesta JSON del resumen (null si no hay pendientes).</summary>
    public static object? Json(ResumenPendientes? r) => r is null ? null : new
    {
        personal_id = r.PersonalId, name = r.Nombre, hallazgos_abiertos = r.HallazgosAbiertos, inspecciones = r.Inspecciones,
    };

    /// <summary>
    /// Pasa los hallazgos abiertos de una persona a otra. Queda en la auditoría de cada inspección y los
    /// teléfonos descargan el cambio. Devuelve cuántos hallazgos pasaron y en qué inspecciones (para avisar).
    /// </summary>
    public static async Task<(int Hallazgos, List<long> Inspecciones)> TraspasarAsync(AppDbContext db, HttpContext? http,
        Personal desde, Personal hacia, CancellationToken ct)
    {
        var hallazgos = await Abiertos(db, desde.Id).ToListAsync(ct);
        if (hallazgos.Count == 0) return (0, []);
        foreach (var h in hallazgos) h.ResponsableId = hacia.Id;
        var inspecciones = hallazgos.GroupBy(h => h.InspeccionId).ToList();
        foreach (var grupo in inspecciones)
        {
            var n = grupo.Count();
            await Auditoria.AgregarAsync(db, http, grupo.Key, Auditoria.Acciones.Actualizada,
                [$"Responsable: {desde.Name} → {hacia.Name} (traspaso de pendientes, {n} hallazgo{(n == 1 ? "" : "s")})"], ct);
        }
        await db.SaveChangesAsync(ct);
        foreach (var grupo in inspecciones) await Inspecciones.MarcarCambioAsync(db, grupo.Key, ct);
        return (hallazgos.Count, inspecciones.Select(g => g.Key).ToList());
    }
}

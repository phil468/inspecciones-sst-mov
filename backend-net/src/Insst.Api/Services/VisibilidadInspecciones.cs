using System.Security.Claims;
using Insst.Api.Models;

namespace Insst.Api.Services;

/// <summary>
/// Qué inspecciones puede ver cada usuario. Una sola regla para la lista, la descarga y el
/// detalle (en Laravel, el detalle por local_id usaba una regla más estricta que la lista).
/// </summary>
public static class VisibilidadInspecciones
{
    /// <summary>Roles que ven todas las inspecciones.</summary>
    private static readonly string[] RolesConVistaCompleta = ["Administrador", "Supervisor", "Operador"];

    public static bool VeTodas(ClaimsPrincipal user) =>
        user.FindAll(ClaimTypes.Role).Any(r =>
            RolesConVistaCompleta.Contains(r.Value, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// El resto ve las que creó y aquellas en las que participa su ficha de personal:
    /// como inspector, responsable, visor o responsable de levantamiento.
    /// A diferencia de Laravel, un inspector sin cargo asignado también cuenta.
    /// </summary>
    public static IQueryable<Inspeccion> Filtrar(IQueryable<Inspeccion> query, ClaimsPrincipal user, long userId, long? personalId)
    {
        if (VeTodas(user)) return query;
        if (personalId is not { } pid) return query.Where(i => i.UserId == userId);

        return query.Where(i =>
            i.UserId == userId
            || i.Inspectores.Any(x => x.PersonalId == pid && x.Personal != null)
            || i.Resultados.Any(r => r.ResponsableId == pid && r.Responsable != null)
            || i.Resultados.Any(r => r.Visores.Any(v => v.PersonalId == pid && v.Personal != null))
            || i.Resultados.Any(r => r.ResponsablesLevantamiento.Any(v => v.PersonalId == pid && v.Personal != null)));
    }
}

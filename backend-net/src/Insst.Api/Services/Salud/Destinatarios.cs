using Insst.Api.Controllers;
using Insst.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services.Salud;

/// <summary>
/// A quién llegan el reporte diario y los avisos de salud: los responsables del sistema activos
/// (Mantenimiento → Responsables del sistema); si no hay, Salud:Destinatarios; y si tampoco, los
/// administradores activos.
/// </summary>
public static class Destinatarios
{
    public static async Task<List<string>> ObtenerAsync(AppDbContext db, OpcionesSalud opciones, CancellationToken ct)
    {
        var responsables = await db.DestinatariosSistema.Where(d => d.Activo && d.ReporteSistema).Select(d => d.Email).ToListAsync(ct);
        if (responsables.Count > 0) return responsables.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var configurados = opciones.Destinatarios.Where(d => !string.IsNullOrWhiteSpace(d)).ToList();
        if (configurados.Count > 0) return configurados;
        return await db.Users.Where(u => u.Activo && u.UserRoles.Any(r => r.Role!.Name == Privilegios.RolAdministrador))
            .Select(u => u.Email).Where(e => e != "").Distinct().ToListAsync(ct);
    }
}

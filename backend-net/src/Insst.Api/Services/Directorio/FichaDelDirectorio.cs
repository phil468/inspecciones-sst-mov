using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services.Directorio;

/// <summary>Datos de una ficha de personal tomados del directorio (.31).</summary>
public static class FichaDelDirectorio
{
    /// <summary>
    /// Copia nombre, DNI, empresa, cargo, área y el correo corporativo (solo si la ficha no tiene) y la deja vigente.
    /// El personal de un área inspectora (SSOMAC) queda como inspector, salvo que un administrador lo haya excluido.
    /// </summary>
    /// <returns>true si se acaba de marcar como inspector.</returns>
    public static bool Llenar(Personal personal, FilaDirectorio fila, long? empresaId, CatalogosResueltos catalogos,
        OpcionesDirectorio opciones)
    {
        personal.DeletedAt = null;
        personal.Dni = fila.Documento;
        personal.Nombres = fila.Nombres;
        personal.ApellidoPaterno = fila.ApellidoPaterno;
        personal.ApellidoMaterno = fila.ApellidoMaterno;
        personal.Name = string.Join(' ', new[] { fila.Nombres, fila.ApellidoPaterno, fila.ApellidoMaterno }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        personal.EmpresaId = empresaId;
        personal.CargoId = catalogos.cargo?.id ?? personal.CargoId;
        personal.AreaId = catalogos.area?.id ?? personal.AreaId;
        // Solo el correo corporativo (@movitecnica.com.pe) se toma del directorio.
        personal.CorreoEmpresa ??= opciones.CorreoCorporativo(fila.Correo);
        personal.AreaDirectorio = CatalogosDelDirectorio.Limpio(fila.Area);
        var marcar = opciones.EsAreaInspectora(fila.Area) && !personal.Inspector
            && personal.InspectorOrigen != OrigenInspector.Excluido;
        if (marcar)
        {
            personal.Inspector = true;
            personal.InspectorOrigen = OrigenInspector.Automatico;
        }
        personal.Estado = 1;
        personal.Cesado = 0;
        personal.FechaCese = null;
        return marcar;
    }

    /// <summary>
    /// Registra en la app (o restaura, si se había borrado o cesado) a una persona vigente del directorio,
    /// con los datos que usa Nuevo Personal: nombre, DNI, correo corporativo, cargo, área y sede (los
    /// catálogos que falten se crean). Si ya está registrada por su documento, se actualiza esa ficha.
    /// </summary>
    public static async Task<Personal> RegistrarAsync(AppDbContext db, CatalogosDelDirectorio catalogos,
        OpcionesDirectorio opciones, FilaDirectorio fila, CancellationToken ct)
    {
        var clave = TextoBusqueda.ClaveDocumento(fila.Documento);
        var existentes = await db.Personal.IgnoreQueryFilters().Where(p => p.Dni != null && p.Dni.EndsWith(clave)).ToListAsync(ct);
        var existente = existentes.Where(p => TextoBusqueda.ClaveDocumento(p.Dni) == clave)
            .OrderBy(p => p.DeletedAt != null).FirstOrDefault();

        var empresaId = existente?.EmpresaId ?? await EmpresaPorDefectoAsync(db, ct);
        var r = await catalogos.ResolverAsync(empresaId, fila.Sede, fila.Puesto, fila.Area, crear: true, _ => true, ct);
        var personal = existente ?? new Personal();
        Llenar(personal, fila, empresaId, r, opciones);
        if (existente is null) db.Personal.Add(personal);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (existente is null)
        {
            // Otra petición la registró al mismo tiempo (el DNI es único): se usa ese registro.
            db.Entry(personal).State = EntityState.Detached;
            return await db.Personal.AsNoTracking().FirstAsync(p => p.Dni == fila.Documento, ct);
        }
        return personal;
    }

    /// <summary>
    /// Empresa para el personal que entra solo desde el directorio: la única activa o, si hay varias,
    /// la de Movitécnica. Null si no se puede decidir.
    /// </summary>
    public static async Task<long?> EmpresaPorDefectoAsync(AppDbContext db, CancellationToken ct)
    {
        var activas = await db.Empresas.Where(e => e.Activo).Select(e => new { e.Id, e.Name }).ToListAsync(ct);
        if (activas.Count == 1) return activas[0].Id;
        var movitecnica = activas.Where(e => TextoBusqueda.Normalizar(e.Name).Contains("movitecnica")).ToList();
        return movitecnica.Count == 1 ? movitecnica[0].Id : null;
    }
}

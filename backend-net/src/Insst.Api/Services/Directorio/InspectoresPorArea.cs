using Insst.Api.Data;
using Insst.Api.Services.Salud;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Services.Directorio;

/// <summary>Lo que hizo una pasada de la tarea.</summary>
/// <param name="FichasCreadas">Personal de SSOMAC que aún no estaba en la app: se registró desde el directorio.</param>
/// <param name="SinEmpresa">No se registraron porque no se pudo decidir la empresa (hay varias activas).</param>
public record ResultadoInspectores(int Marcados, int Desmarcados, int CuentasCreadas, int SinCorreoCorporativo,
    int FichasCreadas = 0, int SinEmpresa = 0);

/// <summary>
/// Marca como inspector al personal de la app que en el directorio (.31) está en un área inspectora
/// (Directorio:AreasInspectoras, por defecto SSOMAC) y le crea su cuenta si tiene correo corporativo.
/// Quien está vigente en esas áreas y aún no tiene ficha en la app se registra desde el directorio
/// (no se recrea si su ficha existe borrada o cesada: eso lo decidió una persona).
/// Quita la marca a quien salió de esas áreas (la haya puesto la tarea o una persona); quien nunca
/// estuvo en ellas conserva la marca puesta a mano. Para saber si salió se guarda el área del
/// directorio de cada ficha (personal.area_directorio). La marca que un administrador quitó a alguien
/// del área (excluido) no se vuelve a poner. Corre una vez al día.
/// </summary>
public sealed class InspectoresPorArea(
    IServiceScopeFactory scopes, DirectorioPersonal directorio, IOptions<OpcionesDirectorio> opciones,
    ILogger<InspectoresPorArea> log, RegistroTareas? registro = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var horas = opciones.Value.HorasEntreImportaciones;
        if (horas <= 0 || !directorio.Configurado || opciones.Value.AreasInspectoras.Length == 0) return;
        try { await Task.Delay(TimeSpan.FromMinutes(3), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try { await AplicarAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudieron actualizar los inspectores por área");
                registro?.Registrar(RegistroTareas.InspectoresPorArea, false, ex.Message);
            }
            try { await Task.Delay(TimeSpan.FromHours(horas), ct); } catch (OperationCanceledException) { return; }
        }
    }

    public async Task<ResultadoInspectores> AplicarAsync(CancellationToken ct)
    {
        var o = opciones.Value;
        var datos = await directorio.ObtenerAsync(ct);
        var porDocumento = datos.Vigentes
            .GroupBy(f => TextoBusqueda.ClaveDocumento(f.Documento))
            .ToDictionary(g => g.Key, g => g.First());

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var fichas = await db.Personal.Where(p => p.Cesado == 0 && p.Dni != null).ToListAsync(ct);

        var marcadas = new List<Models.Personal>();
        var desmarcados = 0;
        var cambios = 0;
        foreach (var p in fichas)
        {
            // Quien no está vigente en el directorio no cambia (puede ser personal externo).
            if (!porDocumento.TryGetValue(TextoBusqueda.ClaveDocumento(p.Dni), out var fila)) continue;
            var enArea = o.EsAreaInspectora(fila.Area);
            var estaba = o.EsAreaInspectora(p.AreaDirectorio) || p.InspectorOrigen == OrigenInspector.Automatico;
            var area = CatalogosDelDirectorio.Limpio(fila.Area);
            if (p.AreaDirectorio != area) { p.AreaDirectorio = area; cambios++; }
            if (!enArea && p.InspectorOrigen == OrigenInspector.Excluido) { p.InspectorOrigen = null; cambios++; }

            if (enArea && !p.Inspector && p.InspectorOrigen != OrigenInspector.Excluido)
            {
                p.Inspector = true;
                p.InspectorOrigen = OrigenInspector.Automatico;
                p.CorreoEmpresa ??= o.CorreoCorporativo(fila.Correo);
                marcadas.Add(p);
            }
            else if (!enArea && estaba && p.Inspector)
            {
                p.Inspector = false;
                p.InspectorOrigen = null;
                desmarcados++;
            }
        }
        if (marcadas.Count + desmarcados + cambios > 0) await db.SaveChangesAsync(ct);

        // Personal vigente de SSOMAC que aún no está en la app (ni borrado ni cesado): se registra.
        var conFicha = (await db.Personal.IgnoreQueryFilters().Where(p => p.Dni != null).Select(p => p.Dni).ToListAsync(ct))
            .Select(TextoBusqueda.ClaveDocumento).ToHashSet();
        var nuevas = porDocumento.Where(x => x.Key.Length > 0 && !conFicha.Contains(x.Key) && o.EsAreaInspectora(x.Value.Area))
            .Select(x => x.Value).ToList();
        var creadas = 0;
        var sinEmpresa = 0;
        if (nuevas.Count > 0)
        {
            var empresaId = await FichaDelDirectorio.EmpresaPorDefectoAsync(db, ct);
            if (empresaId is null)
            {
                sinEmpresa = nuevas.Count;
                log.LogWarning("No se registró el personal de SSOMAC que falta ({Cantidad}): hay varias empresas activas", nuevas.Count);
            }
            else
            {
                var catalogos = scope.ServiceProvider.GetRequiredService<CatalogosDelDirectorio>();
                foreach (var fila in nuevas)
                {
                    var ficha = new Models.Personal();
                    try
                    {
                        var r0 = await catalogos.ResolverAsync(empresaId, fila.Sede, fila.Puesto, fila.Area, crear: true, _ => true, ct);
                        FichaDelDirectorio.Llenar(ficha, fila, empresaId, r0, o);
                        db.Personal.Add(ficha);
                        await db.SaveChangesAsync(ct);
                        marcadas.Add(ficha);
                        creadas++;
                        log.LogInformation("Personal {PersonalId} (documento {Documento}) de SSOMAC registrado desde el directorio",
                            ficha.Id, ficha.Dni);
                    }
                    catch (DbUpdateException ex)
                    {
                        log.LogWarning(ex, "No se pudo registrar desde el directorio a la persona con documento {Documento}", fila.Documento);
                        db.ChangeTracker.Clear();
                    }
                }
            }
        }

        // La cuenta solo se abre sola con correo corporativo.
        var cuentas = 0;
        var sinCorreo = 0;
        foreach (var p in marcadas)
        {
            if (!o.EsCorreoCorporativo(p.CorreoEmpresa)) { sinCorreo++; continue; }
            try
            {
                if (await CuentasInspector.AsegurarAsync(db, p, soloCuentaLibre: true, ct) == "usuario_creado") cuentas++;
            }
            catch (DbUpdateException ex)
            {
                log.LogWarning(ex, "No se pudo crear la cuenta del inspector {PersonalId}", p.Id);
                db.ChangeTracker.Clear();
            }
        }

        var r = new ResultadoInspectores(marcadas.Count - creadas, desmarcados, cuentas, sinCorreo, creadas, sinEmpresa);
        if (r.Marcados + r.Desmarcados + r.FichasCreadas > 0)
            log.LogInformation("Inspectores por área: {Creadas} ficha(s) nueva(s), {Marcados} marcado(s), {Desmarcados} desmarcado(s), {Cuentas} cuenta(s) creada(s)",
                r.FichasCreadas, r.Marcados, r.Desmarcados, r.CuentasCreadas);
        registro?.Registrar(RegistroTareas.InspectoresPorArea, sinEmpresa == 0,
            $"Áreas: {string.Join(", ", o.AreasInspectoras)}. {r.FichasCreadas} registrado(s) desde el directorio, "
            + $"{r.Marcados} marcado(s) como inspector, {r.Desmarcados} desmarcado(s), {r.CuentasCreadas} cuenta(s) creada(s)"
            + (r.SinCorreoCorporativo > 0 ? $", {r.SinCorreoCorporativo} sin correo corporativo (sin cuenta)" : "")
            + (sinEmpresa > 0 ? $", {sinEmpresa} sin registrar porque hay varias empresas activas" : "") + ".");
        return r;
    }
}

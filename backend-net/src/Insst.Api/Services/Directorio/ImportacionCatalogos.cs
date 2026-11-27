using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services.Salud;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Services.Directorio;

/// <summary>Lo que hizo una importación. Las listas traen los nombres creados.</summary>
public record ResultadoImportacion(
    int SedesEnDirectorio, List<string> SedesCreadas, int AreasEnDirectorio, List<string> AreasCreadas,
    string? Aviso);

/// <summary>
/// Trae al catálogo las sedes y áreas que usa el personal vigente del directorio (.31). Solo crea las
/// que faltan (comparando sin tildes ni mayúsculas): no borra, no renombra y no reactiva las que un
/// administrador desactivó. Las áreas son de una empresa: se usa la indicada o, si hay una sola, esa.
/// Corre al arrancar, una vez al día y con el botón "Actualizar desde el directorio".
/// </summary>
public sealed class ImportacionCatalogos(
    IServiceScopeFactory scopes, DirectorioPersonal directorio, IOptions<OpcionesDirectorio> opciones,
    ILogger<ImportacionCatalogos> log, RegistroTareas? registro = null) : BackgroundService
{
    private readonly SemaphoreSlim _candado = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var horas = opciones.Value.HorasEntreImportaciones;
        if (horas <= 0 || !directorio.Configurado) return;
        await Task.Delay(TimeSpan.FromMinutes(2), ct); // deja arrancar la app primero
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await ImportarAsync(null, sedes: true, areas: true, ct);
                if (r.SedesCreadas.Count + r.AreasCreadas.Count > 0)
                    log.LogInformation("Directorio: {Sedes} sede(s) y {Areas} área(s) nuevas importadas",
                        r.SedesCreadas.Count, r.AreasCreadas.Count);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudieron importar las sedes y áreas del directorio");
            }
            // ImportarAsync deja la corrida (o el error) en el registro para el reporte diario.
            await Task.Delay(TimeSpan.FromHours(horas), ct);
        }
    }

    public async Task<ResultadoImportacion> ImportarAsync(long? empresaId, bool sedes, bool areas, CancellationToken ct,
        bool manual = false)
    {
        try
        {
            var r = await ImportarSinRegistroAsync(empresaId, sedes, areas, ct);
            registro?.Registrar(RegistroTareas.SedesYAreas, true, Resumen(r, sedes, areas), manual);
            return r;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            registro?.Registrar(RegistroTareas.SedesYAreas, false, ex.Message, manual);
            throw;
        }
    }

    private static string Resumen(ResultadoImportacion r, bool sedes, bool areas)
    {
        static string Nombres(List<string> l) => l.Count == 0 ? "" : ": " + string.Join(", ", l.Take(10)) + (l.Count > 10 ? "…" : "");
        var partes = new List<string>();
        if (sedes) partes.Add($"{r.SedesEnDirectorio} sedes en el directorio, {r.SedesCreadas.Count} nuevas{Nombres(r.SedesCreadas)}");
        if (areas) partes.Add($"{r.AreasEnDirectorio} áreas en el directorio, {r.AreasCreadas.Count} nuevas{Nombres(r.AreasCreadas)}");
        if (r.Aviso is not null) partes.Add(r.Aviso);
        return string.Join(". ", partes) + ".";
    }

    private async Task<ResultadoImportacion> ImportarSinRegistroAsync(long? empresaId, bool sedes, bool areas, CancellationToken ct)
    {
        var datos = await directorio.ObtenerAsync(ct);
        static List<string> Distintos(IEnumerable<string?> valores) => valores
            .Select(CatalogosDelDirectorio.Limpio).Where(v => v is not null).Select(v => v!)
            .GroupBy(TextoBusqueda.Normalizar).Select(g => g.First()).OrderBy(v => v).ToList();
        var sedesDirectorio = Distintos(datos.Vigentes.Select(f => f.Sede));
        var areasDirectorio = Distintos(datos.Vigentes.Select(f => f.Area));

        await _candado.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sedesCreadas = new List<string>();
            var areasCreadas = new List<string>();
            string? aviso = null;

            if (sedes)
            {
                // Incluye las desactivadas (y borradas): no se vuelven a crear.
                var existentes = (await db.Fundos.IgnoreQueryFilters().Select(f => f.Nombre).ToListAsync(ct))
                    .Select(TextoBusqueda.Normalizar).ToHashSet();
                foreach (var nombre in sedesDirectorio.Where(n => !existentes.Contains(TextoBusqueda.Normalizar(n))))
                {
                    db.Fundos.Add(new Fundo { Nombre = nombre, Activo = true });
                    sedesCreadas.Add(nombre);
                }
            }

            if (areas)
            {
                var empresa = empresaId;
                if (empresa is null)
                {
                    var activas = await db.Empresas.OrderBy(e => e.Id).Select(e => e.Id).Take(2).ToListAsync(ct);
                    if (activas.Count == 1) empresa = activas[0];
                    else aviso = "Hay más de una empresa: elige a cuál pertenecen las áreas.";
                }
                else if (!await db.Empresas.AnyAsync(e => e.Id == empresa, ct))
                {
                    aviso = "La empresa indicada no existe.";
                    empresa = null;
                }

                if (empresa is { } id)
                {
                    var existentes = (await db.Areas.IgnoreQueryFilters().Where(a => a.EmpresaId == id)
                            .Select(a => a.Name).ToListAsync(ct))
                        .Select(TextoBusqueda.Normalizar).ToHashSet();
                    foreach (var nombre in areasDirectorio.Where(n => !existentes.Contains(TextoBusqueda.Normalizar(n))))
                    {
                        db.Areas.Add(new Area { Name = nombre, EmpresaId = id, Activo = true });
                        areasCreadas.Add(nombre);
                    }
                }
            }

            if (sedesCreadas.Count + areasCreadas.Count > 0) await db.SaveChangesAsync(ct);
            return new ResultadoImportacion(sedesDirectorio.Count, sedesCreadas, areasDirectorio.Count, areasCreadas, aviso);
        }
        finally
        {
            _candado.Release();
        }
    }
}

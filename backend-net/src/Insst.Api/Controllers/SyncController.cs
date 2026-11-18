using System.Globalization;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Controllers;

/// <summary>
/// Sincronización offline, parte de descarga (servidor → dispositivo).
/// La subida (POST sync/inspecciones, sync/registros, sync/inspecciones/delete) va en otra fase.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/sync")]
public class SyncController(AppDbContext db, IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> json) : ControllerBase
{
    /// <summary>Margen al descargar cambios, por desfases de reloj y escrituras en curso.</summary>
    private const int MargenDescargaMinutos = 5;

    /// <summary>Permisos con los que el catálogo de personal incluye DNI y correo.</summary>
    public static readonly string[] PermisosDatosPersonales = ["inspecciones.create", "inspecciones.update", "personal.create", "personal.update"];

    // ---------------------------------------------------------------- Catálogos

    /// <summary>
    /// Catálogos para trabajar sin conexión. El dispositivo envía la versión de cada uno
    /// (versiones[nombre]=huella) y solo recibe los que cambiaron.
    /// </summary>
    [HttpGet("catalogos")]
    public async Task<IActionResult> Catalogos(CancellationToken ct)
    {
        var verDatosPersonales = PermisosDatosPersonales.Any(User.TienePermiso);
        var catalogos = new Dictionary<string, object>
        {
            ["campanias"] = await db.Campanias.AsNoTracking().Where(c => c.Activo)
                .OrderByDescending(c => c.AnioInicio).ThenBy(c => c.Id)
                .Select(c => new CampaniaDto(c.Id, c.Nombre, c.AnioInicio, c.AnioFin, c.Activo, c.CreatedAt, c.UpdatedAt, c.DeletedAt))
                .ToListAsync(ct),
            ["fundos"] = await db.Fundos.AsNoTracking().Where(f => f.Activo).OrderBy(f => f.Nombre).ThenBy(f => f.Id)
                .Select(f => new FundoDto(f.Id, f.Nombre, f.Ubicacion, f.Activo, f.CreatedAt, f.UpdatedAt, f.DeletedAt)
                    { NumeroTrabajadores = f.NumeroTrabajadores })
                .ToListAsync(ct),
            ["empresas"] = await db.Empresas.AsNoTracking().Where(e => e.Activo).OrderBy(e => e.Name).ThenBy(e => e.Id)
                .Select(e => new EmpresaDto(e.Id, e.Name, e.RazonSocial, e.Ruc, e.Domicilio, e.ActividadEconomica,
                    e.IdempresaNisira, e.Activo, e.CreatedAt, e.UpdatedAt, e.DeletedAt))
                .ToListAsync(ct),
            ["areas"] = await db.Areas.AsNoTracking().Where(a => a.Activo).OrderBy(a => a.Name).ThenBy(a => a.Id)
                .Select(a => new AreaDto(a.Id, a.EmpresaId, a.IdareaNisira, a.Name, a.CentroCosto, a.Activo,
                    a.CreatedAt, a.UpdatedAt, a.DeletedAt,
                    a.Empresa == null ? null : new IdNombre(a.Empresa.Id, a.Empresa.Name)))
                .ToListAsync(ct),
            ["cargos"] = await db.Cargos.AsNoTracking().Where(c => c.Estado != 0).OrderBy(c => c.Name).ThenBy(c => c.Id)
                .Select(c => new CargoDto(c.Id, c.Name, c.IdcargoNisira, c.FechacreacionNisira, c.EmpresaId,
                    c.TipoDePuestoId, c.ReportaA, c.Estado != 0, c.CreatedAt, c.UpdatedAt, c.DeletedAt,
                    c.Empresa == null ? null : new IdNombre(c.Empresa.Id, c.Empresa.Name)))
                .ToListAsync(ct),
            ["tipos_trabajador"] = await db.TiposDeTrabajador.AsNoTracking().Where(t => t.Estado == 1)
                .OrderBy(t => t.Name).ThenBy(t => t.Id)
                .Select(t => new TipoDeTrabajadorDto(t.Id, t.IdtipotrabajadorNisira, t.Name, t.EmpresaId, t.Estado != 0,
                    t.CreatedAt, t.UpdatedAt, t.DeletedAt,
                    t.Empresa == null ? null : new IdNombre(t.Empresa.Id, t.Empresa.Name)))
                .ToListAsync(ct),
            ["tipos_personal"] = await db.TiposDePersonal.AsNoTracking().Where(t => t.Estado == 1)
                .OrderBy(t => t.Name).ThenBy(t => t.Id)
                .Select(t => new TipoDePersonalDto(t.Id, t.IdtipopersonalNisira, t.Name, t.EmpresaId, t.Estado != 0,
                    t.CreatedAt, t.UpdatedAt, t.DeletedAt,
                    t.Empresa == null ? null : new IdNombre(t.Empresa.Id, t.Empresa.Name)))
                .ToListAsync(ct),
            ["planillas"] = await db.Planillas.AsNoTracking().Where(p => p.Estado == 1)
                .OrderBy(p => p.Name).ThenBy(p => p.Id)
                .Select(p => new PlanillaDto(p.Id, p.Name, p.IdplanillaNisira, p.EmpresaId, p.Estado != 0,
                    p.CreatedAt, p.UpdatedAt, p.DeletedAt,
                    p.Empresa == null ? null : new IdNombre(p.Empresa.Id, p.Empresa.Name)))
                .ToListAsync(ct),
            // Personal no cesado, para elegir inspectores y responsables. El DNI y el correo solo
            // llegan a quien los necesita (buscar y crear inspectores, gestionar personal); el resto
            // recibe esos campos vacíos. En Laravel llegaban a cualquier usuario.
            ["personal"] = await db.Personal.AsNoTracking().Where(p => p.Cesado == 0)
                .OrderBy(p => p.Nombres).ThenBy(p => p.Id)
                .Select(p => new PersonalCatalogoDto(p.Id, verDatosPersonales ? p.Dni : null, p.Nombres,
                    p.ApellidoPaterno, p.ApellidoMaterno, p.EmpresaId, p.AreaId, p.CargoId, p.Inspector,
                    p.Cesado != 0, verDatosPersonales ? p.CorreoEmpresa : null, p.Name))
                .ToListAsync(ct),
        };

        var cambiados = new Dictionary<string, object>();
        var versiones = new Dictionary<string, string>();
        foreach (var (nombre, items) in catalogos)
        {
            // Huella del contenido: detecta altas, bajas y cambios, también los hechos directo en la base.
            var contenido = JsonSerializer.SerializeToUtf8Bytes(items, json.Value.JsonSerializerOptions);
            versiones[nombre] = Convert.ToHexStringLower(MD5.HashData(contenido));
            if (Request.Query[$"versiones[{nombre}]"].ToString() != versiones[nombre])
                cambiados[nombre] = items;
        }

        return Ok(new
        {
            success = true,
            message = "Catálogos descargados exitosamente",
            data = cambiados,
            versiones,
            timestamp = Iso8601(DateTime.UtcNow),
        });
    }

    // ---------------------------------------------------------------- Inspecciones

    [HttpGet("inspecciones")]
    public async Task<IActionResult> Inspecciones(
        [FromQuery(Name = "ultima_sincronizacion")] string? ultimaSincronizacion,
        [FromQuery] string? limit, [FromQuery(Name = "per_page")] string? perPageTexto,
        [FromQuery] string? page, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var desde = LeerFecha(ultimaSincronizacion, "ultima_sincronizacion", errores);
        var porPagina = LeerEntero(perPageTexto ?? limit, perPageTexto is null ? "limit" : "per_page", 1, 500, 250, errores);
        var pagina = LeerEntero(page, "page", 1, int.MaxValue, 1, errores);
        if (errores.Count > 0) return UnprocessableEntity(new { success = false, errors = errores });

        // Antes de consultar: lo que cambie durante la descarga entra en la siguiente.
        var inicioDescarga = DateTime.UtcNow;
        desde = desde?.AddMinutes(-MargenDescargaMinutos);

        var query = await VisiblesAsync(ct);
        if (desde is { } d) query = query.Where(i => i.ServerUpdatedAt > d || i.ServerUpdatedAt == null);

        var total = await query.CountAsync(ct);
        var data = await query
            .OrderByDescending(i => i.FechaHoraInspeccion).ThenByDescending(i => i.Id)
            .Skip((pagina - 1) * porPagina).Take(porPagina)
            .Select(AInspeccionDto)
            .AsSplitQuery()
            .ToListAsync(ct);

        // Borradas: solo identificadores, para que cualquier dispositivo elimine su copia.
        var borradas = db.Inspecciones.IgnoreQueryFilters().AsNoTracking().Where(i => i.DeletedAt != null);
        if (desde is { } d2) borradas = borradas.Where(i => i.DeletedAt > d2);
        var deleted = await borradas.OrderByDescending(i => i.DeletedAt).Take(porPagina)
            .Select(i => new Tombstone(i.LocalId, i.DeletedAt)).ToListAsync(ct);

        return Ok(new
        {
            success = true,
            message = "Inspecciones descargadas exitosamente",
            data,
            deleted,
            total,
            pagination = new Paginacion(total, porPagina, pagina, Math.Max(1, (int)Math.Ceiling(total / (double)porPagina))),
            timestamp = Iso8601(inicioDescarga),
        });
    }

    /// <summary>Una inspección por local_id, para refrescarla antes de editar.</summary>
    [HttpGet("inspecciones/show/{localId}")]
    public async Task<IActionResult> Inspeccion(string localId, CancellationToken ct)
    {
        var inspeccion = await (await VisiblesAsync(ct))
            .Where(i => i.LocalId == localId)
            .Select(AInspeccionDto)
            .AsSplitQuery()
            .FirstOrDefaultAsync(ct);

        return inspeccion is null
            ? NotFound(new { success = false, message = "Inspección no encontrada" })
            : Ok(new { success = true, data = inspeccion });
    }

    /// <summary>Inspecciones eliminadas, para propagar los borrados en cada ciclo de auto-sync.</summary>
    [HttpGet("inspecciones/deleted")]
    public async Task<IActionResult> Borradas([FromQuery] string? since, CancellationToken ct)
    {
        var query = db.Inspecciones.IgnoreQueryFilters().AsNoTracking().Where(i => i.DeletedAt != null);
        if (!string.IsNullOrWhiteSpace(since))
        {
            var errores = new Dictionary<string, string[]>();
            var desde = LeerFecha(since, "since", errores);
            if (errores.Count > 0) return UnprocessableEntity(new { success = false, errors = errores });
            query = query.Where(i => i.DeletedAt > desde);
        }

        var data = await query.OrderByDescending(i => i.DeletedAt).Take(200)
            .Select(i => new Tombstone(i.LocalId, i.DeletedAt)).ToListAsync(ct);
        return Ok(new { success = true, data, total = data.Count });
    }

    // ---------------------------------------------------------------- Registros (módulo heredado)

    [HttpGet("registros")]
    public async Task<IActionResult> Registros(
        [FromQuery(Name = "ultima_sincronizacion")] string? ultimaSincronizacion,
        [FromQuery] string? limit, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var desde = LeerFecha(ultimaSincronizacion, "ultima_sincronizacion", errores);
        var limite = LeerEntero(limit, "limit", 1, 500, 100, errores);
        if (errores.Count > 0) return UnprocessableEntity(new { success = false, errors = errores });

        var userId = User.UserId();
        var query = db.Registros.AsNoTracking().Where(r => r.UserId == userId);
        if (desde is { } d) query = query.Where(r => r.UpdatedAt > d);

        var data = await query.OrderByDescending(r => r.FechaRegistro).ThenByDescending(r => r.Id).Take(limite)
            .Select(r => new RegistroDto(r.Id, r.LocalId, r.UserId, r.CampaniaId, r.FundoId, r.Cantidad,
                r.NumeroTractor, r.Observaciones, r.FechaRegistro, r.Synced, r.SyncedAt, r.CreatedAt, r.UpdatedAt,
                r.DeletedAt,
                r.User == null ? null : new UserMini(r.User.Id, r.User.Name, r.User.Email),
                r.Campania == null ? null : new CampaniaMini(r.Campania.Id, r.Campania.Nombre),
                r.Fundo == null ? null : new FundoMini(r.Fundo.Id, r.Fundo.Nombre)))
            .ToListAsync(ct);

        return Ok(new
        {
            success = true,
            message = "Registros descargados exitosamente",
            data,
            total = data.Count,
            timestamp = Iso8601(DateTime.UtcNow),
        });
    }

    [HttpGet("status")]
    public async Task<IActionResult> Estado(CancellationToken ct)
    {
        var userId = User.UserId();
        var registros = db.Registros.AsNoTracking().Where(r => r.UserId == userId);
        var ultimo = await registros.OrderByDescending(r => r.FechaRegistro).Select(r => r.UpdatedAt).FirstOrDefaultAsync(ct);

        return Ok(new
        {
            success = true,
            data = new
            {
                total_registros = await registros.CountAsync(ct),
                sincronizados = await registros.CountAsync(r => r.Synced, ct),
                pendientes = await registros.CountAsync(r => !r.Synced, ct),
                ultima_actualizacion = ultimo,
                timestamp_servidor = Iso8601(DateTime.UtcNow),
            },
        });
    }

    // ---------------------------------------------------------------- Apoyo

    private async Task<IQueryable<Inspeccion>> VisiblesAsync(CancellationToken ct)
    {
        var userId = User.UserId();
        var personalId = await db.Users.Where(u => u.Id == userId).Select(u => u.PersonalId).FirstOrDefaultAsync(ct);
        return VisibilidadInspecciones.Filtrar(db.Inspecciones.AsNoTracking(), User, userId, personalId);
    }

    /// <summary>Proyección de una inspección con todas sus relaciones, en el formato de Laravel.</summary>
    private Expression<Func<Inspeccion, InspeccionDto>> AInspeccionDto => i => new InspeccionDto(
        i.Id, i.LocalId, i.UserId, i.EmpresaId, i.AreaId, i.FundoId, i.TipoInspeccion, i.TipoInspeccionOtro,
        i.VigenciaDesde, i.VigenciaHasta, i.RazonSocial, i.Ruc, i.Domicilio, i.ActividadEconomica,
        i.ZonaInspeccionada, i.NumeroRegistro, i.FechaHoraInspeccion, i.Comentario, i.Objetivo,
        i.DescripcionCausa, i.ConclusionesRecomendaciones, i.Synced, i.SyncedAt, i.CreatedAt, i.UpdatedAt,
        i.DeletedAt, i.Version,
        i.User == null ? null : new UserMini(i.User.Id, i.User.Name, i.User.Email),
        i.Empresa == null ? null : new EmpresaMini(i.Empresa.Id, i.Empresa.Name, i.Empresa.RazonSocial, i.Empresa.Ruc),
        i.Area == null ? null : new AreaMini(i.Area.Id, i.Area.Name, i.Area.EmpresaId),
        i.Areas.Where(a => a.Area != null).OrderBy(a => a.Id)
            .Select(a => new AreaDeInspeccion(a.Area!.Id, a.Area.Name,
                new PivotArea(a.InspeccionId, a.AreaId, a.CreatedAt, a.UpdatedAt)))
            .ToList(),
        db.Fundos.Where(f => f.Id == i.FundoId).Select(f => new FundoMini(f.Id, f.Nombre)).FirstOrDefault(),
        i.Inspectores.Where(x => x.Personal != null).OrderBy(x => x.Id)
            .Select(x => new InspectorDeInspeccion(x.Personal!.Id, x.Personal.Nombres, x.Personal.ApellidoPaterno,
                x.Personal.ApellidoMaterno,
                new PivotInspector(x.InspeccionId, x.PersonalId, x.LocalId, x.FechaFirma, x.FirmaDigital,
                    x.CreatedAt, x.UpdatedAt)))
            .ToList(),
        i.Resultados
            .OrderBy(r => r.NivelRiesgo == "Alto" ? 0 : r.NivelRiesgo == "Medio" ? 1 : 2).ThenBy(r => r.Id)
            .Select(r => new ResultadoDto(
                r.Id, r.LocalId, r.InspeccionId, r.ResponsableId, r.Descripcion, r.RegistroFotograficoInicial,
                r.FotoInicialEstado, r.FotoInicialComentario, r.FotoInicialAprobadorId, r.FotoInicialAprobadaAt,
                r.NivelRiesgo, r.AccionTomar, r.Estado, r.FechaCierre, r.RegistroFotograficoFinal,
                r.FotoFinalEstado, r.FotoFinalComentario, r.FotoFinalAprobadorId, r.FotoFinalAprobadaAt,
                r.Synced, r.SyncedAt, r.CreatedAt, r.UpdatedAt, r.DeletedAt,
                r.Visores.Where(v => v.Personal != null).OrderBy(v => v.Id)
                    .Select(v => new PersonaDeResultado(v.Personal!.Id, v.Personal.Nombres, v.Personal.ApellidoPaterno,
                        v.Personal.ApellidoMaterno,
                        new PivotResultadoPersona(v.ResultadoId, v.PersonalId, v.CreatedAt, v.UpdatedAt, v.LocalId)))
                    .ToList(),
                r.ResponsablesLevantamiento.Where(v => v.Personal != null).OrderBy(v => v.Id)
                    .Select(v => new PersonaDeResultado(v.Personal!.Id, v.Personal.Nombres, v.Personal.ApellidoPaterno,
                        v.Personal.ApellidoMaterno,
                        new PivotResultadoPersona(v.ResultadoId, v.PersonalId, v.CreatedAt, v.UpdatedAt, v.LocalId)))
                    .ToList(),
                r.Responsable == null ? null
                    : new PersonaMini(r.Responsable.Id, r.Responsable.Nombres, r.Responsable.ApellidoPaterno, r.Responsable.ApellidoMaterno),
                r.FotoFinalAprobador == null ? null
                    : new PersonaMini(r.FotoFinalAprobador.Id, r.FotoFinalAprobador.Nombres, r.FotoFinalAprobador.ApellidoPaterno, r.FotoFinalAprobador.ApellidoMaterno),
                r.FotoInicialAprobador == null ? null
                    : new PersonaMini(r.FotoInicialAprobador.Id, r.FotoInicialAprobador.Nombres, r.FotoInicialAprobador.ApellidoPaterno, r.FotoInicialAprobador.ApellidoMaterno))
                { AreaId = r.AreaId, Comentarios = r.Comentarios })
            .ToList(),
        i.ResponsableRegistro == null ? null : new ResponsableRegistroDto(
            i.ResponsableRegistro.Id, i.ResponsableRegistro.LocalId, i.ResponsableRegistro.InspeccionId,
            i.ResponsableRegistro.PersonalId, i.ResponsableRegistro.FechaFirma, i.ResponsableRegistro.FirmaDigital,
            i.ResponsableRegistro.CreatedAt, i.ResponsableRegistro.UpdatedAt, i.ResponsableRegistro.DeletedAt,
            i.ResponsableRegistro.Personal == null ? null
                : new PersonaMini(i.ResponsableRegistro.Personal.Id, i.ResponsableRegistro.Personal.Nombres,
                    i.ResponsableRegistro.Personal.ApellidoPaterno, i.ResponsableRegistro.Personal.ApellidoMaterno)));

    /// <summary>Formato de now()->toIso8601String() de Laravel: "2026-11-07T11:31:28+00:00".</summary>
    private static string Iso8601(DateTime utc) =>
        utc.ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture);

    private static DateTime? LeerFecha(string? texto, string campo, Dictionary<string, string[]> errores)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        if (DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out var fecha))
            return fecha.UtcDateTime;
        errores[campo] = [$"El campo {campo} no es una fecha válida."];
        return null;
    }

    private static int LeerEntero(string? texto, string campo, int minimo, int maximo, int porDefecto,
        Dictionary<string, string[]> errores)
    {
        if (string.IsNullOrWhiteSpace(texto)) return porDefecto;
        if (int.TryParse(texto, NumberStyles.None, CultureInfo.InvariantCulture, out var valor) && valor >= minimo && valor <= maximo)
            return valor;
        errores[campo] = [$"El campo {campo} debe ser un entero entre {minimo} y {maximo}."];
        return porDefecto;
    }
}

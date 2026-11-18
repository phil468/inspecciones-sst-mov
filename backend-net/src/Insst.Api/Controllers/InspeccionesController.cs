using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>
/// Inspecciones fuera de la sincronización: el detalle por id (la app lo usa para refrescar una
/// inspección después de aprobar o subir una foto) y la plantilla Excel.
///
/// La lista, crear, editar y borrar por id de Laravel (GET/POST/PUT/DELETE inspecciones) no se
/// migran: la app no las usa, porque todo cambio pasa por sync/inspecciones.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/inspecciones")]
public class InspeccionesController(AppDbContext db) : ControllerBase
{
    public const string LimitePlantilla = "plantilla";

    /// <summary>
    /// Usa la misma regla de visibilidad que la lista. En Laravel, un usuario sin ficha de
    /// personal veía cualquier inspección con un hallazgo sin responsable (null === null),
    /// y Operador y Supervisor no podían abrir inspecciones que sí veían en la lista.
    /// </summary>
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        if (!await db.Inspecciones.AnyAsync(i => i.Id == id, ct))
            return NotFound(new { success = false, message = "Inspección no encontrada" });

        if (!await Inspecciones.EsVisibleAsync(db, User, id, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "No tienes permiso para ver esta inspección" });

        var data = await db.Inspecciones.AsNoTracking().Where(i => i.Id == id)
            .Select(i => new InspeccionDetalleDto(
                i.Id, i.LocalId, i.UserId, i.EmpresaId, i.AreaId, i.FundoId, i.TipoInspeccion, i.TipoInspeccionOtro,
                i.VigenciaDesde, i.VigenciaHasta, i.RazonSocial, i.Ruc, i.Domicilio, i.ActividadEconomica,
                i.ZonaInspeccionada, i.NumeroRegistro, i.FechaHoraInspeccion, i.Comentario, i.Objetivo,
                i.DescripcionCausa, i.ConclusionesRecomendaciones, i.Synced, i.SyncedAt, i.CreatedAt, i.UpdatedAt,
                i.DeletedAt, i.Version,
                i.User == null ? null : new UserMini(i.User.Id, i.User.Name, i.User.Email),
                i.Empresa == null ? null : new EmpresaMini(i.Empresa.Id, i.Empresa.Name, i.Empresa.RazonSocial, i.Empresa.Ruc),
                db.Fundos.Where(f => f.Id == i.FundoId).Select(f => new FundoMini(f.Id, f.Nombre)).FirstOrDefault(),
                i.Area == null ? null : new AreaMini(i.Area.Id, i.Area.Name, i.Area.EmpresaId),
                i.Areas.Where(a => a.Area != null).OrderBy(a => a.Id)
                    .Select(a => new AreaDeInspeccion(a.Area!.Id, a.Area.Name,
                        new PivotArea(a.InspeccionId, a.AreaId, a.CreatedAt, a.UpdatedAt)))
                    .ToList(),
                i.Inspectores.Where(x => x.Personal != null).OrderBy(x => x.Id)
                    .Select(x => new InspectorDetalle(x.Personal!.Id, x.Personal.Nombres, x.Personal.ApellidoPaterno,
                        x.Personal.ApellidoMaterno, x.Personal.CargoId,
                        new PivotInspector(x.InspeccionId, x.PersonalId, x.LocalId, x.FechaFirma, x.FirmaDigital,
                            x.CreatedAt, x.UpdatedAt)))
                    .ToList(),
                i.ResponsablesArea.OrderBy(r => r.Id)
                    .Select(r => new ResponsableAreaDto(r.Id, r.LocalId, r.InspeccionId, r.AreaId, r.PersonalId,
                        r.CreatedAt, r.UpdatedAt, r.DeletedAt,
                        r.Personal == null ? null : new PersonaMini(r.Personal.Id, r.Personal.Nombres, r.Personal.ApellidoPaterno, r.Personal.ApellidoMaterno),
                        r.Area == null ? null : new AreaNombre(r.Area.Id, r.Area.Name)))
                    .ToList(),
                i.Resultados.OrderBy(r => r.Id)
                    .Select(r => new ResultadoDetalleDto(
                        r.Id, r.LocalId, r.InspeccionId, r.ResponsableId, r.Descripcion, r.RegistroFotograficoInicial,
                        r.FotoInicialEstado, r.FotoInicialComentario, r.FotoInicialAprobadorId, r.FotoInicialAprobadaAt,
                        r.NivelRiesgo, r.AccionTomar, r.Estado, r.FechaCierre, r.RegistroFotograficoFinal,
                        r.FotoFinalEstado, r.FotoFinalComentario, r.FotoFinalAprobadorId, r.FotoFinalAprobadaAt,
                        r.Synced, r.SyncedAt, r.CreatedAt, r.UpdatedAt, r.DeletedAt,
                        r.Responsables.OrderBy(x => x.Id)
                            .Select(x => new ResultadoResponsableDto(x.Id, x.LocalId, x.ResultadoId, x.PersonalId,
                                x.CreatedAt, x.UpdatedAt, x.DeletedAt,
                                x.Personal == null ? null : new PersonaMini(x.Personal.Id, x.Personal.Nombres, x.Personal.ApellidoPaterno, x.Personal.ApellidoMaterno)))
                            .ToList(),
                        r.Responsable == null ? null : new PersonaConCargo(r.Responsable.Id, r.Responsable.Nombres,
                            r.Responsable.ApellidoPaterno, r.Responsable.ApellidoMaterno, r.Responsable.CargoId),
                        r.Visores.Where(v => v.Personal != null).OrderBy(v => v.Id)
                            .Select(v => new PersonaDeResultadoDetalle(v.Personal!.Id, v.Personal.Nombres,
                                v.Personal.ApellidoPaterno, v.Personal.ApellidoMaterno, v.Personal.CargoId,
                                new PivotResultadoPersona(v.ResultadoId, v.PersonalId, v.CreatedAt, v.UpdatedAt, v.LocalId)))
                            .ToList(),
                        r.ResponsablesLevantamiento.Where(v => v.Personal != null).OrderBy(v => v.Id)
                            .Select(v => new PersonaDeResultadoDetalle(v.Personal!.Id, v.Personal.Nombres,
                                v.Personal.ApellidoPaterno, v.Personal.ApellidoMaterno, v.Personal.CargoId,
                                new PivotResultadoPersona(v.ResultadoId, v.PersonalId, v.CreatedAt, v.UpdatedAt, v.LocalId)))
                            .ToList(),
                        r.FotoFinalAprobador == null ? null : new PersonaConCargo(r.FotoFinalAprobador.Id,
                            r.FotoFinalAprobador.Nombres, r.FotoFinalAprobador.ApellidoPaterno,
                            r.FotoFinalAprobador.ApellidoMaterno, r.FotoFinalAprobador.CargoId),
                        r.FotoInicialAprobador == null ? null : new PersonaConCargo(r.FotoInicialAprobador.Id,
                            r.FotoInicialAprobador.Nombres, r.FotoInicialAprobador.ApellidoPaterno,
                            r.FotoInicialAprobador.ApellidoMaterno, r.FotoInicialAprobador.CargoId))
                    {
                        AreaId = r.AreaId,
                        Area = r.Area == null ? null : new AreaNombre(r.Area.Id, r.Area.Name),
                        Comentarios = r.Comentarios,
                    })
                    .ToList(),
                i.ResponsableRegistro == null ? null : new ResponsableRegistroDetalleDto(
                    i.ResponsableRegistro.Id, i.ResponsableRegistro.LocalId, i.ResponsableRegistro.InspeccionId,
                    i.ResponsableRegistro.PersonalId, i.ResponsableRegistro.FechaFirma, i.ResponsableRegistro.FirmaDigital,
                    i.ResponsableRegistro.CreatedAt, i.ResponsableRegistro.UpdatedAt, i.ResponsableRegistro.DeletedAt,
                    i.ResponsableRegistro.Personal == null ? null : new PersonaConCargo(
                        i.ResponsableRegistro.Personal.Id, i.ResponsableRegistro.Personal.Nombres,
                        i.ResponsableRegistro.Personal.ApellidoPaterno, i.ResponsableRegistro.Personal.ApellidoMaterno,
                        i.ResponsableRegistro.Personal.CargoId))))
            .AsSplitQuery()
            .FirstAsync(ct);

        return Ok(new { success = true, data });
    }

    /// <summary>
    /// Formato de inspección en Excel, lleno con los datos y las fotos. La app manda el local_id.
    /// Si el usuario no puede ver la inspección responde 404, igual que Laravel.
    /// </summary>
    [HttpGet("{localId}/template")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(LimitePlantilla)]
    public async Task<IActionResult> Plantilla(string localId, [FromServices] PlantillaExcel plantilla,
        [FromServices] ILogger<InspeccionesController> log, CancellationToken ct)
    {
        var personalId = await Inspecciones.PersonalIdAsync(db, User, ct);
        var id = await VisibilidadInspecciones
            .Filtrar(db.Inspecciones.Where(i => i.LocalId == localId), User, User.UserId(), personalId)
            .Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
        if (id is null)
            return NotFound(new { success = false, message = "Inspección no encontrada" });

        try
        {
            var archivo = await plantilla.GenerarAsync(id.Value, ct);
            if (archivo is null) return NotFound(new { success = false, message = "Inspección no encontrada" });
            return File(archivo.Value.Contenido,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", archivo.Value.Nombre);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Error al generar la plantilla de la inspección {Id}", id);
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { success = false, message = "Error al generar/descargar la plantilla" });
        }
    }
}

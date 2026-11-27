using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>Fotos privadas de los hallazgos y su flujo de aprobación.</summary>
[ApiController]
[Authorize]
[Route("api/v1")]
public class FotosController(AppDbContext db, FotoStorage fotos, INotificador notificador, IAvisosEnVivo avisos, ILogger<FotosController> log) : ControllerBase
{
    public const string LimiteFotos = "fotos";

    private static readonly Dictionary<string, string> TiposMime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".png"] = "image/png", [".webp"] = "image/webp",
    };

    /// <summary>
    /// Entrega una foto solo a quien puede ver la inspección a la que pertenece. Responde 404
    /// también cuando falta el acceso, para no revelar qué fotos existen.
    /// </summary>
    [HttpGet("fotos")]
    [EnableRateLimiting(LimiteFotos)]
    public async Task<IActionResult> Ver([FromQuery] string? path, CancellationToken ct)
    {
        var ruta = FotoStorage.NormalizarRuta(path);
        var resultado = ruta is null ? null : await db.ResultadosInspeccion.AsNoTracking()
            .Where(r => r.RegistroFotograficoInicial == ruta || r.RegistroFotograficoFinal == ruta)
            .Select(r => new { r.InspeccionId })
            .FirstOrDefaultAsync(ct);

        var absoluta = ruta is null ? null : Path.GetFullPath(Path.Combine(fotos.Raiz, ruta));
        if (resultado is null
            || !absoluta!.StartsWith(fotos.Raiz + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !await Inspecciones.EsVisibleAsync(db, User, resultado.InspeccionId, ct)
            || !System.IO.File.Exists(absoluta))
        {
            return NotFound(new { success = false, message = "Foto no encontrada" });
        }

        Response.Headers.CacheControl = "private, max-age=3600";
        Response.Headers.XContentTypeOptions = "nosniff";
        return PhysicalFile(absoluta, TiposMime.GetValueOrDefault(Path.GetExtension(absoluta), "application/octet-stream"));
    }

    /// <summary>
    /// El responsable del hallazgo sube la foto que prueba la corrección; queda "pendiente" hasta
    /// que un inspector la apruebe (el hallazgo se cierra) o la rechace (sigue Abierto).
    /// </summary>
    [HttpPost("resultados/{id:long}/foto-final")]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> SubirFotoFinal(long id, [FromBody] FotoFinalRequest? body, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(body?.Foto))
            return UnprocessableEntity(new { success = false, errors = new Dictionary<string, string[]> { ["foto"] = ["El campo foto es obligatorio."] } });

        var resultado = await BuscarAsync(id, ct);
        if (resultado is null) return NoEncontrado();

        var personalId = await Inspecciones.PersonalIdAsync(db, User, ct);
        var esResponsable = personalId is { } pid && resultado.ResponsableId == pid;
        if (!esResponsable && !Inspecciones.EsAdministrador(User))
            return Prohibido("Solo el responsable del hallazgo puede subir la foto final");

        if (EstadosHallazgo.EsCerrado(resultado.Estado))
            return BadRequest(new { success = false, message = "El hallazgo ya está cerrado" });

        var ruta = await fotos.GuardarAsync(body.Foto, "inspecciones/fotos_finales", $"levantamiento_{id}", ct);
        if (ruta is null)
            return BadRequest(new { success = false, message = "La imagen no es válida. Usa una foto JPG, PNG o WebP de hasta 10 MB." });

        resultado.RegistroFotograficoFinal = ruta;
        resultado.FotoFinalEstado = "pendiente";
        resultado.FotoFinalComentario = null;
        resultado.FotoFinalAprobadorId = null;
        resultado.FotoFinalAprobadaAt = null;
        await Auditoria.AgregarAsync(db, HttpContext, resultado.InspeccionId, Auditoria.Acciones.FotoFinalSubida,
            [$"Hallazgo: {Auditoria.Valor(resultado.Descripcion)}"], ct);
        await db.SaveChangesAsync(ct);
        await Inspecciones.MarcarCambioAsync(db, resultado.InspeccionId, ct);
        await avisos.InspeccionesCambiaronAsync();

        return Ok(new
        {
            success = true,
            message = "Foto de levantamiento subida correctamente. Pendiente de validación por el inspector.",
            data = new { registro_fotografico_final = ruta, foto_final_estado = "pendiente" },
        });
    }

    [HttpPost("resultados/{id:long}/foto-inicial/aprobar")]
    public async Task<IActionResult> AprobarFotoInicial(long id, [FromBody] AprobacionRequest? body, CancellationToken ct)
    {
        if (ValidarAprobacion(body) is { } invalida) return invalida;

        var resultado = await BuscarAsync(id, ct);
        if (resultado is null) return NoEncontrado();

        var personalId = await Inspecciones.PersonalIdAsync(db, User, ct);
        if (!await PuedeAprobarAsync(resultado.InspeccionId, personalId, ct))
            return Prohibido("Solo los inspectores asignados pueden aprobar/rechazar fotos");

        if (string.IsNullOrEmpty(resultado.RegistroFotograficoInicial))
            return BadRequest(new { success = false, message = "No hay foto inicial para aprobar" });
        if (EstadosHallazgo.EsCerrado(resultado.Estado))
            return BadRequest(new { success = false, message = "El hallazgo ya está cerrado" });

        var aprobar = body!.Accion == "aprobar";
        resultado.FotoInicialEstado = aprobar ? "aprobada" : "rechazada";
        resultado.FotoInicialComentario = body.Comentario;
        resultado.FotoInicialAprobadorId = personalId;
        resultado.FotoInicialAprobadaAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await Inspecciones.MarcarCambioAsync(db, resultado.InspeccionId, ct);
        await avisos.InspeccionesCambiaronAsync();

        return Ok(new
        {
            success = true,
            message = aprobar ? "Foto inicial aprobada correctamente" : "Foto inicial rechazada",
            data = await AprobacionAsync(id, ct),
        });
    }

    /// <summary>
    /// El inspector valida la foto del levantamiento. Si la aprueba, el hallazgo pasa a Cerrado con
    /// fecha de cierre de hoy (Lima) y se avisa al responsable; si la rechaza, sigue Abierto.
    /// A diferencia de Laravel, una foto ya aprobada no se vuelve a aprobar (eso cambiaba la
    /// fecha de cierre), e inspectores sin cargo asignado también pueden validar.
    /// </summary>
    [HttpPost("resultados/{id:long}/foto-final/aprobar")]
    [HttpPost("resultados/{id:long}/foto-final/validar")]
    public async Task<IActionResult> AprobarFotoFinal(long id, [FromBody] AprobacionRequest? body, CancellationToken ct)
    {
        if (ValidarAprobacion(body) is { } invalida) return invalida;

        var resultado = await BuscarAsync(id, ct);
        if (resultado is null) return NoEncontrado();

        var personalId = await Inspecciones.PersonalIdAsync(db, User, ct);
        if (!await PuedeAprobarAsync(resultado.InspeccionId, personalId, ct))
            return Prohibido("Solo los inspectores asignados pueden aprobar/rechazar fotos");

        if (string.IsNullOrEmpty(resultado.RegistroFotograficoFinal))
            return BadRequest(new { success = false, message = "No hay foto final para aprobar" });

        var aprobar = body!.Accion == "aprobar";
        if (EstadosHallazgo.EsCerrado(resultado.Estado))
            return BadRequest(new { success = false, message = "El hallazgo ya está cerrado" });

        resultado.FotoFinalEstado = aprobar ? "aprobada" : "rechazada";
        resultado.FotoFinalComentario = body.Comentario;
        resultado.FotoFinalAprobadorId = personalId;
        resultado.FotoFinalAprobadaAt = DateTime.UtcNow;
        if (aprobar)
        {
            resultado.Estado = Valores.Cerrado;
            resultado.FechaCierre = EstadosHallazgo.HoyLima();
        }
        var detalle = new List<string> { $"Hallazgo: {Auditoria.Valor(resultado.Descripcion)}" };
        if (aprobar) detalle.Add("Estado: Abierto → Cerrado");
        if (!string.IsNullOrWhiteSpace(body.Comentario)) detalle.Add($"Comentario: {Auditoria.Valor(body.Comentario)}");
        await Auditoria.AgregarAsync(db, HttpContext, resultado.InspeccionId,
            aprobar ? Auditoria.Acciones.FotoFinalAprobada : Auditoria.Acciones.FotoFinalRechazada, detalle, ct);
        await db.SaveChangesAsync(ct);
        await Inspecciones.MarcarCambioAsync(db, resultado.InspeccionId, ct);
        await avisos.InspeccionesCambiaronAsync();

        // La validación ya quedó guardada: un fallo al avisar no la deshace.
        object? notificacion = null;
        try
        {
            var personas = resultado.ResponsableId is { } responsable ? new List<long> { responsable } : [];
            if (personas.Count > 0)
                notificacion = await notificador.NotificarPersonasAsync(resultado.InspeccionId, personas, ct);
        }
        catch (Exception e)
        {
            log.LogError(e, "Error al enviar notificaciones después de validar la foto final");
        }

        return Ok(new
        {
            success = true,
            message = aprobar
                ? "Foto final aprobada. El hallazgo quedó Cerrado."
                : "Foto final rechazada. El responsable debe subir una nueva foto.",
            data = await AprobacionAsync(id, ct),
            notificacion,
        });
    }

    /// <summary>Historial de aprobaciones. El aprobador va sin datos personales (en Laravel incluía su DNI).</summary>
    [HttpGet("resultados/{id:long}/aprobaciones")]
    public async Task<IActionResult> Historial(long id, CancellationToken ct)
    {
        var r = await db.ResultadosInspeccion.AsNoTracking().Where(x => x.Id == id && x.Inspeccion != null)
            .Select(x => new
            {
                x.InspeccionId,
                x.FotoInicialEstado, x.FotoInicialComentario, x.FotoInicialAprobadaAt,
                Inicial = x.FotoInicialAprobador == null ? null : new PersonaMini(x.FotoInicialAprobador.Id,
                    x.FotoInicialAprobador.Nombres, x.FotoInicialAprobador.ApellidoPaterno, x.FotoInicialAprobador.ApellidoMaterno),
                x.FotoFinalEstado, x.FotoFinalComentario, x.FotoFinalAprobadaAt,
                Final = x.FotoFinalAprobador == null ? null : new PersonaMini(x.FotoFinalAprobador.Id,
                    x.FotoFinalAprobador.Nombres, x.FotoFinalAprobador.ApellidoPaterno, x.FotoFinalAprobador.ApellidoMaterno),
            })
            .FirstOrDefaultAsync(ct);
        if (r is null) return NoEncontrado();

        if (!await Inspecciones.EsVisibleAsync(db, User, r.InspeccionId, ct))
            return Prohibido("No tienes permiso para ver este historial");

        return Ok(new
        {
            success = true,
            data = new
            {
                foto_inicial = new { estado = r.FotoInicialEstado, comentario = r.FotoInicialComentario, aprobador = r.Inicial, aprobada_at = r.FotoInicialAprobadaAt },
                foto_final = new { estado = r.FotoFinalEstado, comentario = r.FotoFinalComentario, aprobador = r.Final, aprobada_at = r.FotoFinalAprobadaAt },
            },
        });
    }

    // ---------------------------------------------------------------- Apoyo

    /// <summary>Hallazgo no borrado de una inspección no borrada.</summary>
    private Task<ResultadoInspeccion?> BuscarAsync(long id, CancellationToken ct) =>
        db.ResultadosInspeccion.FirstOrDefaultAsync(r => r.Id == id && r.Inspeccion != null, ct);

    /// <summary>Inspector asignado a la inspección (tenga o no cargo) o Administrador.</summary>
    private async Task<bool> PuedeAprobarAsync(long inspeccionId, long? personalId, CancellationToken ct) =>
        Inspecciones.EsAdministrador(User)
        || (personalId is { } pid && await db.InspeccionInspectores
            .AnyAsync(x => x.InspeccionId == inspeccionId && x.PersonalId == pid && x.Personal != null, ct));

    private UnprocessableEntityObjectResult? ValidarAprobacion(AprobacionRequest? body)
    {
        var errores = new Dictionary<string, string[]>();
        if (body?.Accion is not ("aprobar" or "rechazar")) errores["accion"] = ["La acción debe ser aprobar o rechazar."];
        if (body?.Comentario?.Length > 500) errores["comentario"] = ["El comentario no debe superar 500 caracteres."];
        return errores.Count > 0 ? UnprocessableEntity(new { success = false, errors = errores }) : null;
    }

    private Task<ResultadoAprobacionDto> AprobacionAsync(long id, CancellationToken ct) =>
        db.ResultadosInspeccion.AsNoTracking().Where(r => r.Id == id)
            .Select(r => new ResultadoAprobacionDto(
                r.Id, r.LocalId, r.InspeccionId, r.ResponsableId, r.Descripcion, r.RegistroFotograficoInicial,
                r.FotoInicialEstado, r.FotoInicialComentario, r.FotoInicialAprobadorId, r.FotoInicialAprobadaAt,
                r.NivelRiesgo, r.AccionTomar, r.Estado, r.FechaCierre, r.RegistroFotograficoFinal, r.FotoFinalEstado,
                r.FotoFinalComentario, r.FotoFinalAprobadorId, r.FotoFinalAprobadaAt, r.Synced, r.SyncedAt,
                r.CreatedAt, r.UpdatedAt, r.DeletedAt)
            {
                FechaLimite = r.FechaLimite,
                FotoInicialAprobador = r.FotoInicialAprobador == null ? null : new PersonaMini(r.FotoInicialAprobador.Id,
                    r.FotoInicialAprobador.Nombres, r.FotoInicialAprobador.ApellidoPaterno, r.FotoInicialAprobador.ApellidoMaterno),
                FotoFinalAprobador = r.FotoFinalAprobador == null ? null : new PersonaMini(r.FotoFinalAprobador.Id,
                    r.FotoFinalAprobador.Nombres, r.FotoFinalAprobador.ApellidoPaterno, r.FotoFinalAprobador.ApellidoMaterno),
            })
            .FirstAsync(ct);

    private NotFoundObjectResult NoEncontrado() => NotFound(new { success = false, message = "Hallazgo no encontrado" });

    private ObjectResult Prohibido(string mensaje) =>
        StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = mensaje });
}

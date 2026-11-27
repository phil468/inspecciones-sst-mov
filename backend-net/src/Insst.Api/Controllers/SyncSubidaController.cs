using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>
/// Sincronización offline, parte de subida (dispositivo → servidor).
///
/// Mismas reglas que Laravel: crear exige inspecciones.create y modificar inspecciones.update;
/// el conflicto se detecta por versión (o por fecha, si el dispositivo aún no la tiene); una
/// inspección borrada que llega desde un dispositivo se restaura.
///
/// Correcciones respecto a Laravel:
/// - Solo se modifica una inspección que el usuario puede ver.
/// - Un hallazgo que pertenece a otra inspección se rechaza; antes se movía de inspección.
/// - Una ruta de foto en texto solo se acepta si ya era la de ese hallazgo, para no poder
///   apuntar a fotos ajenas.
/// - Los id de personal, áreas y responsables se validan antes de guardar (antes daban error 500).
/// - Un registro de otro usuario no se puede sobrescribir.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/sync")]
public class SyncSubidaController(AppDbContext db, FotoStorage fotos, IAvisosEnVivo avisos, ILogger<SyncSubidaController> log) : ControllerBase
{
    // ---------------------------------------------------------------- Inspecciones

    /// <summary>Una inspección puede traer varias fotos en base64 de hasta 10 MB cada una.</summary>
    [HttpPost("inspecciones")]
    [RequestSizeLimit(200_000_000)]
    public async Task<IActionResult> SubirInspecciones([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var raiz = new Entrada(cuerpo, "", errores);
        var lista = raiz.Lista("inspecciones");
        if (lista is null)
        {
            errores["inspecciones"] = ["El campo inspecciones es obligatorio y debe ser una lista."];
            return Rechazo(errores);
        }

        var recibidas = lista.Select(e => new Entrada(e.Objeto, e.Ruta.TrimStart('.'), errores)).ToList();
        var datos = recibidas.Select(Leer).ToList();
        if (errores.Count == 0) await ValidarReferenciasAsync(datos, errores, ct);
        if (errores.Count > 0) return Rechazo(errores);

        var userId = User.UserId();
        var personalId = await db.Users.Where(u => u.Id == userId).Select(u => u.PersonalId).FirstOrDefaultAsync(ct);
        var puedeCrear = User.TienePermiso("inspecciones.create");
        var puedeActualizar = User.TienePermiso("inspecciones.update");
        var perfil = PerfilDe(User);

        var sincronizados = new List<object>();
        var conError = new List<object>();

        var estrategia = db.Database.CreateExecutionStrategy();
        await estrategia.ExecuteAsync(async () =>
        {
            sincronizados.Clear();
            conError.Clear();
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            foreach (var recibida in datos)
            {
                var d = recibida;
                var existente = await db.Inspecciones.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(i => i.LocalId == d.LocalId, ct);

                if (existente is not null)
                {
                    if (!puedeActualizar)
                    {
                        conError.Add(new { local_id = d.LocalId, server_id = existente.Id, message = "No tienes permiso para modificar inspecciones", forbidden = true });
                        continue;
                    }

                    var visible = await VisibilidadInspecciones
                        .Filtrar(db.Inspecciones.IgnoreQueryFilters().Where(i => i.Id == existente.Id), User, userId, personalId)
                        .AnyAsync(ct);
                    if (!visible)
                    {
                        conError.Add(new { local_id = d.LocalId, server_id = existente.Id, message = "No tienes permiso para modificar esta inspección", forbidden = true });
                        continue;
                    }

                    var estabaBorrada = existente.DeletedAt is not null;
                    if (estabaBorrada) existente.DeletedAt = null; // el dispositivo no sabía del borrado: se acepta su versión

                    var hayConflicto = d.Version is { } v
                        ? v != existente.Version
                        : d.UpdatedAt is { } u && Fechas.Utc(u) < (existente.UpdatedAt ?? DateTime.MinValue);

                    if (!estabaBorrada && hayConflicto)
                    {
                        conError.Add(new
                        {
                            local_id = d.LocalId,
                            server_id = existente.Id,
                            message = "Conflicto: la inspección en el servidor es más reciente",
                            conflict = true,
                            server_version = existente.Version,
                            server_updated_at = existente.UpdatedAt is { } su ? Fechas.IsoUtc(su) : null,
                            client_updated_at = d.UpdatedAt is { } cu ? Fechas.IsoOffset(cu) : null,
                        });
                        continue;
                    }

                    var errorHallazgos = await HallazgosDeOtraInspeccionAsync(d, existente.Id, ct)
                        ?? await CerradosSinFotoAsync(d, existente.Id, ct);
                    if (errorHallazgos is not null)
                    {
                        conError.Add(new { local_id = d.LocalId, server_id = existente.Id, message = errorHallazgos });
                        continue;
                    }

                    // Con todos sus hallazgos cerrados, la inspección ya no se edita (salvo el administrador).
                    // Solo se aceptan las firmas que faltaban.
                    if (perfil != Perfil.Administrador && await EstaCerradaAsync(existente.Id, ct))
                    {
                        if (await GuardarFirmasFaltantesAsync(existente, d, ct))
                        {
                            MarcarCambio(existente);
                            await GuardarConFechaAsync(existente, DateTime.UtcNow, ct);
                            sincronizados.Add(new { local_id = d.LocalId, server_id = existente.Id, version = existente.Version, message = "La inspección está cerrada: solo se guardaron las firmas" });
                        }
                        else
                        {
                            conError.Add(new { local_id = d.LocalId, server_id = existente.Id, message = MensajeCerrada, locked = true });
                        }
                        continue;
                    }

                    var (ajustada, errorRegla) = await ReglasDePlanificacionAsync(d, existente, perfil, personalId, ct);
                    if (errorRegla is not null)
                    {
                        conError.Add(new { local_id = d.LocalId, server_id = existente.Id, message = errorRegla });
                        continue;
                    }

                    // El inspector no cambia el tipo ni la vigencia de una inspección existente.
                    var (tipoPrevio, otroPrevio, desdePrevio, hastaPrevio) =
                        (existente.TipoInspeccion, existente.TipoInspeccionOtro, existente.VigenciaDesde, existente.VigenciaHasta);
                    Copiar(ajustada, existente);
                    if (perfil == Perfil.Operador)
                        (existente.TipoInspeccion, existente.TipoInspeccionOtro, existente.VigenciaDesde, existente.VigenciaHasta) =
                            (tipoPrevio, otroPrevio, desdePrevio, hastaPrevio);
                    d = ajustada;
                    MarcarCambio(existente);
                    var bloqueados = await GuardarRelacionesAsync(existente, d, perfil == Perfil.Administrador, personalId, ct);
                    await GuardarConFechaAsync(existente, d.UpdatedAt is { } cliente ? Fechas.Utc(cliente) : DateTime.UtcNow, ct);

                    sincronizados.Add(new
                    {
                        local_id = d.LocalId, server_id = existente.Id, version = existente.Version,
                        message = bloqueados > 0
                            ? $"Inspección actualizada. {bloqueados} hallazgo(s) cerrado(s) no se modificaron."
                            : "Inspección actualizada exitosamente",
                        hallazgos_bloqueados = bloqueados,
                    });
                    continue;
                }

                if (!puedeCrear)
                {
                    conError.Add(new { local_id = d.LocalId, message = "No tienes permiso para crear inspecciones", forbidden = true });
                    continue;
                }

                var errorNueva = await HallazgosDeOtraInspeccionAsync(d, null, ct) ?? await CerradosSinFotoAsync(d, null, ct);
                if (errorNueva is not null)
                {
                    conError.Add(new { local_id = d.LocalId, message = errorNueva });
                    continue;
                }

                var (paraCrear, errorCrear) = await ReglasDePlanificacionAsync(d, null, perfil, personalId, ct);
                if (errorCrear is not null)
                {
                    conError.Add(new { local_id = d.LocalId, message = errorCrear });
                    continue;
                }
                d = paraCrear;

                var nueva = new Inspeccion { LocalId = d.LocalId, UserId = userId, Version = 0 };
                Copiar(d, nueva);
                nueva.CreatedAt = d.CreatedAt is { } c ? Fechas.Muro(c) : DateTime.UtcNow;
                MarcarCambio(nueva);
                db.Inspecciones.Add(nueva);
                await db.SaveChangesAsync(ct);
                await GuardarRelacionesAsync(nueva, d, perfil == Perfil.Administrador, personalId, ct);
                await GuardarConFechaAsync(nueva, d.UpdatedAt is { } up ? Fechas.Muro(up) : DateTime.UtcNow, ct);

                sincronizados.Add(new { local_id = d.LocalId, server_id = nueva.Id, version = nueva.Version, message = "Inspección sincronizada exitosamente" });
            }

            await tx.CommitAsync(ct);
        });
        if (sincronizados.Count > 0) await avisos.InspeccionesCambiaronAsync();

        return Ok(new
        {
            success = true,
            message = "Sincronización de inspecciones completada",
            data = new { sincronizados, duplicados = Array.Empty<object>(), errores = conError },
            summary = new
            {
                total_recibidos = datos.Count,
                sincronizados = sincronizados.Count,
                duplicados = 0,
                errores = conError.Count,
            },
        });
    }

    /// <summary>Borrado lógico de una inspección pedido por un dispositivo.</summary>
    [HttpPost("inspecciones/delete")]
    public async Task<IActionResult> BorrarInspeccion([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var localId = new Entrada(cuerpo, "", errores).Texto("local_id", requerido: true);
        if (errores.Count > 0) return Rechazo(errores.ToDictionary(e => e.Key.TrimStart('.'), e => e.Value));

        if (!User.TienePermiso("inspecciones.delete"))
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "No tienes permiso para eliminar inspecciones" });

        var userId = User.UserId();
        var personalId = await db.Users.Where(u => u.Id == userId).Select(u => u.PersonalId).FirstOrDefaultAsync(ct);
        var inspeccion = await VisibilidadInspecciones
            .Filtrar(db.Inspecciones.Where(i => i.LocalId == localId), User, userId, personalId)
            .FirstOrDefaultAsync(ct);

        if (inspeccion is null)
            return NotFound(new { success = false, message = "Inspección no encontrada en el servidor" });

        var ahora = DateTime.UtcNow;
        inspeccion.DeletedAt = ahora;
        await db.SaveChangesAsync(ct);
        await avisos.InspeccionesCambiaronAsync();
        return Ok(new { success = true, message = "Inspección eliminada en servidor" });
    }

    // ---------------------------------------------------------------- Registros (módulo heredado)

    [HttpPost("registros")]
    public async Task<IActionResult> SubirRegistros([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var lista = new Entrada(cuerpo, "", errores).Lista("registros");
        if (lista is null)
        {
            errores["registros"] = ["El campo registros es obligatorio y debe ser una lista."];
            return Rechazo(errores);
        }

        var datos = lista.Select(e =>
        {
            var r = new Entrada(e.Objeto, e.Ruta.TrimStart('.'), errores);
            var localId = r.Texto("local_id", requerido: true);
            if (localId is not null && !r.EsUuid(localId)) r.Error("local_id", "El campo local_id debe ser un UUID.");
            var cantidad = r.Decimal("cantidad", requerido: true);
            if (cantidad < 0) r.Error("cantidad", "El campo cantidad debe ser al menos 0.");
            return new
            {
                LocalId = localId!,
                CampaniaId = r.Entero("campania_id", requerido: true),
                FundoId = r.Entero("fundo_id", requerido: true),
                Cantidad = cantidad ?? 0,
                NumeroTractor = r.Texto("numero_tractor", max: 255),
                Observaciones = r.Texto("observaciones"),
                FechaRegistro = r.Fecha("fecha_registro", requerido: true),
                CreatedAt = r.Fecha("created_at"),
                UpdatedAt = r.Fecha("updated_at"),
                Entrada = r,
            };
        }).ToList();

        if (errores.Count == 0)
        {
            var campanias = datos.Select(d => d.CampaniaId!.Value).Distinct().ToList();
            var fundos = datos.Select(d => d.FundoId!.Value).Distinct().ToList();
            var campaniasOk = await db.Campanias.Where(c => campanias.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct);
            var fundosOk = await db.Fundos.Where(f => fundos.Contains(f.Id)).Select(f => f.Id).ToListAsync(ct);
            foreach (var d in datos)
            {
                if (!campaniasOk.Contains(d.CampaniaId!.Value)) d.Entrada.Error("campania_id", "La campaña seleccionada no existe.");
                if (!fundosOk.Contains(d.FundoId!.Value)) d.Entrada.Error("fundo_id", "La sede seleccionada no existe.");
            }
        }
        if (errores.Count > 0) return Rechazo(errores);

        var userId = User.UserId();
        var sincronizados = new List<object>();
        var conError = new List<object>();

        var estrategia = db.Database.CreateExecutionStrategy();
        await estrategia.ExecuteAsync(async () =>
        {
            sincronizados.Clear();
            conError.Clear();
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            foreach (var d in datos)
            {
                var existente = await db.Registros.FirstOrDefaultAsync(r => r.LocalId == d.LocalId, ct);
                if (existente is not null)
                {
                    if (existente.UserId != userId)
                    {
                        conError.Add(new { local_id = d.LocalId, message = "No tienes permiso para modificar este registro", forbidden = true });
                        continue;
                    }

                    if (d.UpdatedAt is { } cliente && Fechas.Utc(cliente) < (existente.UpdatedAt ?? DateTime.MinValue))
                    {
                        conError.Add(new
                        {
                            local_id = d.LocalId,
                            server_id = existente.Id,
                            message = "Conflicto: el registro en el servidor es más reciente",
                            conflict = true,
                            server_updated_at = Fechas.IsoUtc(existente.UpdatedAt!.Value),
                            client_updated_at = Fechas.IsoOffset(cliente),
                        });
                        continue;
                    }

                    // fecha_registro no se cambia, para conservar la referencia temporal original.
                    existente.CampaniaId = d.CampaniaId!.Value;
                    existente.FundoId = d.FundoId!.Value;
                    existente.Cantidad = d.Cantidad;
                    existente.NumeroTractor = d.NumeroTractor;
                    existente.Observaciones = d.Observaciones;
                    existente.Synced = true;
                    existente.SyncedAt = DateTime.UtcNow;
                    var updatedAt = d.UpdatedAt is { } u ? Fechas.Utc(u) : DateTime.UtcNow;
                    await db.SaveChangesAsync(ct);
                    await db.Registros.Where(r => r.Id == existente.Id)
                        .ExecuteUpdateAsync(s => s.SetProperty(r => r.UpdatedAt, updatedAt), ct);

                    sincronizados.Add(new { local_id = d.LocalId, server_id = existente.Id, message = "Registro actualizado exitosamente" });
                    continue;
                }

                var nuevo = new Registro
                {
                    LocalId = d.LocalId,
                    UserId = userId,
                    CampaniaId = d.CampaniaId!.Value,
                    FundoId = d.FundoId!.Value,
                    Cantidad = d.Cantidad,
                    NumeroTractor = d.NumeroTractor,
                    Observaciones = d.Observaciones,
                    FechaRegistro = Fechas.Muro(d.FechaRegistro!.Value),
                    Synced = true,
                    SyncedAt = DateTime.UtcNow,
                    CreatedAt = d.CreatedAt is { } c ? Fechas.Muro(c) : DateTime.UtcNow,
                    UpdatedAt = d.UpdatedAt is { } up ? Fechas.Muro(up) : DateTime.UtcNow,
                };
                db.Registros.Add(nuevo);
                await db.SaveChangesAsync(ct);
                sincronizados.Add(new { local_id = d.LocalId, server_id = nuevo.Id, message = "Registro sincronizado exitosamente" });
            }

            await tx.CommitAsync(ct);
        });

        return Ok(new
        {
            success = true,
            message = "Sincronización completada",
            data = new { sincronizados, duplicados = Array.Empty<object>(), errores = conError },
            summary = new
            {
                total_recibidos = datos.Count,
                sincronizados = sincronizados.Count,
                duplicados = 0,
                errores = conError.Count,
            },
        });
    }

    // ---------------------------------------------------------------- Lectura y validación

    private sealed record InspectorRecibido(long PersonalId, bool TraeFecha, DateOnly? FechaFirma, bool TraeFirma, string? FirmaDigital);

    /// <summary>
    /// TraeFechaLimite: la app la envió (aunque sea vacía). La fecha de cierre no se recibe: la pone
    /// el servidor al cerrar. Visores y responsables de levantamiento ya no se reciben.
    /// </summary>
    private sealed record HallazgoRecibido(
        string LocalId, string Descripcion, string NivelRiesgo, string Estado, string? AccionTomar,
        bool TraeFechaLimite, DateOnly? FechaLimite, string? FotoInicial, string? FotoFinal, long? ResponsableId,
        bool TraeArea, long? AreaId, bool TraeComentarios, string? Comentarios, Entrada Entrada);

    private sealed record InspeccionRecibida(
        string LocalId, long? EmpresaId, long? AreaId, long? FundoId, string TipoInspeccion, string? TipoInspeccionOtro,
        DateTimeOffset? VigenciaDesde, DateTimeOffset? VigenciaHasta, string? RazonSocial, string? Ruc,
        string? Domicilio, string? ActividadEconomica, string? ZonaInspeccionada, string? NumeroRegistro,
        DateTimeOffset FechaHoraInspeccion, string? Comentario, string? Objetivo, string? DescripcionCausa,
        string? ConclusionesRecomendaciones, DateTimeOffset? CreatedAt, DateTimeOffset? UpdatedAt, long? Version,
        List<long>? Areas, List<InspectorRecibido>? Inspectores, List<HallazgoRecibido>? Resultados, Entrada Entrada);

    private static InspeccionRecibida Leer(Entrada e)
    {
        var localId = e.Texto("local_id", requerido: true);
        if (localId is not null && !e.EsUuid(localId)) e.Error("local_id", "El campo local_id debe ser un UUID.");

        // empresa_id no admite vacío en la base; Laravel lo aceptaba y luego fallaba con error 500.
        var empresaId = e.Entero("empresa_id", requerido: true);
        var tipo = e.Texto("tipo_inspeccion", requerido: true);
        if (tipo is not null && !Valores.TiposInspeccion.Contains(tipo))
            e.Error("tipo_inspeccion", "El tipo de inspección no es válido.");

        var areas = e.Lista("areas")?.Select(a => a.Entero("area_id", requerido: true) ?? 0).ToList();

        var inspectores = e.Lista("inspectores")?
            .Select(i =>
            {
                var personal = i.Entero("personal_id", requerido: true);
                var fecha = i.Fecha("fecha_firma");
                return new InspectorRecibido(personal ?? 0, i.Tiene("fecha_firma"), fecha is { } f ? Fechas.Dia(f) : null,
                    i.Tiene("firma_digital"), i.Texto("firma_digital"));
            })
            .Where(i => i.PersonalId != 0)
            .DistinctBy(i => i.PersonalId)
            .ToList();

        var resultados = e.Lista("resultados")?.Select(r =>
        {
            var lid = r.Texto("local_id", requerido: true);
            if (lid is not null && !r.EsUuid(lid)) r.Error("local_id", "El campo local_id debe ser un UUID.");
            var nivel = r.Texto("nivel_riesgo", requerido: true);
            if (nivel is not null && !Valores.NivelesRiesgo.Contains(nivel)) r.Error("nivel_riesgo", "El nivel de riesgo no es válido.");
            // Acepta también los estados anteriores (Pendiente, Ejecutado...) de versiones viejas de la app.
            var estado = EstadosHallazgo.Normalizar(r.Texto("estado"));
            if (estado is null) r.Error("estado", "El estado no es válido.");
            var traeLimite = r.Tiene("fecha_limite");
            var limite = r.Fecha("fecha_limite");
            // Una app anterior manda el plazo en fecha_cierre.
            if (!traeLimite && estado == Valores.Abierto && r.Tiene("fecha_cierre"))
            {
                limite = r.Fecha("fecha_cierre");
                traeLimite = true;
            }
            return new HallazgoRecibido(lid ?? "", r.Texto("descripcion", requerido: true) ?? "", nivel ?? "",
                estado ?? Valores.Abierto, r.Texto("accion_tomar"), traeLimite, limite is { } l ? Fechas.Dia(l) : null,
                r.Texto("registro_fotografico_inicial"), r.Texto("registro_fotografico_final"),
                r.Entero("responsable_id"), r.Tiene("area_id"), r.Entero("area_id"),
                r.Tiene("comentarios"), r.Texto("comentarios", max: 2000), r);
        }).ToList();

        return new InspeccionRecibida(
            localId ?? "", empresaId, e.Entero("area_id"), e.Entero("fundo_id"), tipo ?? "Planeada",
            e.Texto("tipo_inspeccion_otro"), e.Fecha("vigencia_desde"), e.Fecha("vigencia_hasta"),
            e.Texto("razon_social", max: 250), e.Texto("ruc", max: 11), e.Texto("domicilio"),
            e.Texto("actividad_economica", max: 250), e.Texto("zona_inspeccionada"),
            e.Texto("numero_registro", max: 100),
            e.Fecha("fecha_hora_inspeccion", requerido: true) ?? default, e.Texto("comentario"), e.Texto("objetivo"),
            e.Texto("descripcion_causa"), e.Texto("conclusiones_recomendaciones"), e.Fecha("created_at"),
            e.Fecha("updated_at"), e.Entero("version"), areas, inspectores, resultados, e);
    }

    /// <summary>Equivalente a las reglas "exists" de Laravel, consultando cada tabla una sola vez.</summary>
    private async Task ValidarReferenciasAsync(List<InspeccionRecibida> datos, Dictionary<string, string[]> errores, CancellationToken ct)
    {
        var empresas = await Existentes(db.Empresas, datos.Select(d => d.EmpresaId), ct);
        var areas = await Existentes(db.Areas, datos.Select(d => d.AreaId)
            .Concat(datos.SelectMany(d => d.Areas ?? []).Select(a => (long?)a))
            .Concat(datos.SelectMany(d => d.Resultados ?? []).Select(r => r.AreaId)), ct);
        var fundos = await Existentes(db.Fundos, datos.Select(d => d.FundoId), ct);
        var personas = datos.SelectMany(d =>
            (d.Inspectores ?? []).Select(i => (long?)i.PersonalId)
            .Concat((d.Resultados ?? []).Select(r => r.ResponsableId)));
        var personal = await Existentes(db.Personal, personas, ct);

        foreach (var d in datos)
        {
            var e = d.Entrada;
            if (d.EmpresaId is { } em && !empresas.Contains(em)) e.Error("empresa_id", "La empresa seleccionada no existe.");
            if (d.AreaId is { } ar && !areas.Contains(ar)) e.Error("area_id", "El área seleccionada no existe.");
            if (d.FundoId is { } fu && !fundos.Contains(fu)) e.Error("fundo_id", "La sede seleccionada no existe.");
            for (var i = 0; i < (d.Areas?.Count ?? 0); i++)
                if (!areas.Contains(d.Areas![i])) e.Error($"areas.{i}.area_id", "El área seleccionada no existe.");
            for (var i = 0; i < (d.Inspectores?.Count ?? 0); i++)
                if (!personal.Contains(d.Inspectores![i].PersonalId)) e.Error($"inspectores.{i}.personal_id", "El inspector seleccionado no existe.");
            foreach (var r in d.Resultados ?? [])
            {
                if (r.ResponsableId is { } rid && !personal.Contains(rid)) r.Entrada.Error("responsable_id", "El responsable seleccionado no existe.");
                if (r.AreaId is { } rar && !areas.Contains(rar)) r.Entrada.Error("area_id", "El área seleccionada no existe.");
            }
        }
    }

    private static async Task<HashSet<long>> Existentes<T>(IQueryable<T> tabla, IEnumerable<long?> ids, CancellationToken ct) where T : EntidadBase
    {
        var buscados = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        if (buscados.Count == 0) return [];
        return (await tabla.Where(x => buscados.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct)).ToHashSet();
    }

    private async Task<string?> HallazgosDeOtraInspeccionAsync(InspeccionRecibida d, long? inspeccionId, CancellationToken ct)
    {
        var localIds = (d.Resultados ?? []).Select(r => r.LocalId).ToList();
        if (localIds.Count == 0) return null;
        var mismos = db.ResultadosInspeccion.IgnoreQueryFilters().Where(r => localIds.Contains(r.LocalId));
        // Para una inspección nueva, cualquier hallazgo que ya exista es de otra.
        var ajeno = inspeccionId is { } id
            ? await mismos.AnyAsync(r => r.InspeccionId != id, ct)
            : await mismos.AnyAsync(ct);
        return ajeno ? "Algún hallazgo enviado pertenece a otra inspección" : null;
    }

    private const string MensajeCerrada =
        "La inspección está cerrada: todos sus hallazgos están cerrados. Solo un administrador puede modificarla.";

    /// <summary>Tiene hallazgos y todos están cerrados.</summary>
    private async Task<bool> EstaCerradaAsync(long inspeccionId, CancellationToken ct)
    {
        var hallazgos = db.ResultadosInspeccion.Where(r => r.InspeccionId == inspeccionId);
        return await hallazgos.AnyAsync(ct) && await hallazgos.AllAsync(r => r.Estado == Valores.Cerrado, ct);
    }

    /// <summary>
    /// Un hallazgo que pasa a Cerrado necesita la foto final (la toma el inspector en el momento).
    /// No se exige a los que ya estaban cerrados en el servidor (datos anteriores sin foto).
    /// </summary>
    private async Task<string?> CerradosSinFotoAsync(InspeccionRecibida d, long? inspeccionId, CancellationToken ct)
    {
        var resultados = d.Resultados ?? [];
        if (!resultados.Any(r => r.Estado == Valores.Cerrado && string.IsNullOrEmpty(r.FotoFinal))) return null;
        var yaCerrados = inspeccionId is { } id
            ? (await db.ResultadosInspeccion.Where(r => r.InspeccionId == id && r.Estado == Valores.Cerrado)
                .Select(r => r.LocalId).ToListAsync(ct)).ToHashSet()
            : [];
        for (var i = 0; i < resultados.Count; i++)
        {
            var r = resultados[i];
            if (r.Estado == Valores.Cerrado && string.IsNullOrEmpty(r.FotoFinal) && !yaCerrados.Contains(r.LocalId))
                return $"El hallazgo #{i + 1} está Cerrado: falta la foto final (levantamiento).";
        }
        return null;
    }

    /// <summary>En una inspección cerrada solo se guardan las firmas de inspectores que aún no firmaron.</summary>
    private async Task<bool> GuardarFirmasFaltantesAsync(Inspeccion inspeccion, InspeccionRecibida d, CancellationToken ct)
    {
        var recibidas = (d.Inspectores ?? []).Where(i => i.TraeFirma && !string.IsNullOrEmpty(i.FirmaDigital)).ToList();
        if (recibidas.Count == 0) return false;
        var sinFirma = await db.InspeccionInspectores
            .Where(x => x.InspeccionId == inspeccion.Id && (x.FirmaDigital == null || x.FirmaDigital == ""))
            .ToListAsync(ct);
        var cambios = false;
        foreach (var inspector in sinFirma)
        {
            var firma = recibidas.FirstOrDefault(r => r.PersonalId == inspector.PersonalId);
            if (firma is null) continue;
            inspector.FirmaDigital = firma.FirmaDigital;
            inspector.FechaFirma = firma.FechaFirma ?? EstadosHallazgo.HoyLima();
            cambios = true;
        }
        return cambios;
    }

    // ---------------------------------------------------------------- Reglas por rol

    private enum Perfil { Administrador, Supervisor, Operador }

    /// <summary>Cualquier rol que no sea Administrador ni Supervisor sigue las reglas del inspector.</summary>
    private static Perfil PerfilDe(System.Security.Claims.ClaimsPrincipal u) =>
        u.IsInRole("Administrador") ? Perfil.Administrador
        : u.IsInRole("Supervisor") ? Perfil.Supervisor
        : Perfil.Operador;

    /// <summary>
    /// Quién puede planificar:
    /// - Administrador: planeada o no planeada; la planeada exige inspectores y vigencia.
    /// - Supervisor: planeada o no planeada, siempre con vigencia; elige los inspectores.
    /// - Inspector (Operador): solo crea no planeadas, sin vigencia, y él mismo es el inspector.
    ///   En una inspección existente firma, pero no cambia el tipo, la vigencia ni los inspectores.
    /// Devuelve los datos ajustados o el motivo del rechazo.
    /// </summary>
    private async Task<(InspeccionRecibida Datos, string? Error)> ReglasDePlanificacionAsync(
        InspeccionRecibida d, Inspeccion? existente, Perfil perfil, long? personalId, CancellationToken ct)
    {
        string? ErrorVigencia() =>
            d.VigenciaDesde is null || d.VigenciaHasta is null ? "Indica la vigencia de la inspección (desde y hasta)."
            : d.VigenciaHasta < d.VigenciaDesde ? "La vigencia «hasta» no puede ser anterior a «desde»."
            : null;

        switch (perfil)
        {
            case Perfil.Administrador:
                if (d.TipoInspeccion != "Planeada") return (d, null);
                var cantidad = d.Inspectores?.Count
                    ?? (existente is null ? 0 : await db.InspeccionInspectores.CountAsync(x => x.InspeccionId == existente.Id, ct));
                if (cantidad == 0) return (d, "Una inspección planeada debe tener al menos un inspector asignado.");
                return (d, ErrorVigencia());

            case Perfil.Supervisor:
                return (d, ErrorVigencia());

            default:
                if (existente is null)
                {
                    if (d.TipoInspeccion != "No Planeada")
                        return (d, "Como inspector solo puedes crear inspecciones no planeadas.");
                    if (personalId is not { } propio)
                        return (d, "Tu usuario no está vinculado a una ficha de personal. Pide al administrador que la vincule.");
                    var firma = d.Inspectores?.FirstOrDefault(i => i.PersonalId == propio)
                        ?? new InspectorRecibido(propio, false, null, false, null);
                    return (d with { VigenciaDesde = null, VigenciaHasta = null, Inspectores = [firma] }, null);
                }

                // Se conservan los inspectores asignados; de lo recibido solo se toman sus firmas.
                var asignados = await db.InspeccionInspectores.Where(x => x.InspeccionId == existente.Id)
                    .Select(x => x.PersonalId).ToListAsync(ct);
                var inspectores = asignados
                    .Select(id => d.Inspectores?.FirstOrDefault(i => i.PersonalId == id) ?? new InspectorRecibido(id, false, null, false, null))
                    .ToList();
                return (d with { Inspectores = inspectores }, null);
        }
    }

    // ---------------------------------------------------------------- Escritura

    private static void Copiar(InspeccionRecibida d, Inspeccion i)
    {
        i.FundoId = d.FundoId;
        i.EmpresaId = d.EmpresaId!.Value;
        i.AreaId = d.AreaId;
        i.TipoInspeccion = d.TipoInspeccion;
        i.TipoInspeccionOtro = d.TipoInspeccionOtro;
        i.VigenciaDesde = d.VigenciaDesde is { } vd ? Fechas.Muro(vd) : null;
        i.VigenciaHasta = d.VigenciaHasta is { } vh ? Fechas.Muro(vh) : null;
        i.RazonSocial = d.RazonSocial;
        i.Ruc = d.Ruc;
        i.Domicilio = d.Domicilio;
        i.ActividadEconomica = d.ActividadEconomica;
        i.ZonaInspeccionada = d.ZonaInspeccionada;
        if (d.NumeroRegistro is not null) i.NumeroRegistro = d.NumeroRegistro; // ya no se pide; se conserva el anterior
        i.FechaHoraInspeccion = Fechas.Muro(d.FechaHoraInspeccion);
        i.Comentario = d.Comentario;
        i.Objetivo = d.Objetivo;
        i.DescripcionCausa = d.DescripcionCausa;
        i.ConclusionesRecomendaciones = d.ConclusionesRecomendaciones;
        i.Synced = true;
        i.SyncedAt = DateTime.UtcNow;
    }

    /// <summary>Cada cambio sube la versión, que es lo que usan los dispositivos para detectar conflictos.</summary>
    private static void MarcarCambio(Inspeccion i)
    {
        i.Version += 1;
        i.ServerUpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Guarda y deja como updated_at la fecha que envió el dispositivo, como hacía Laravel
    /// (SaveChanges pondría la hora del servidor).
    /// </summary>
    private async Task GuardarConFechaAsync(Inspeccion inspeccion, DateTime updatedAt, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        await db.Inspecciones.IgnoreQueryFilters().Where(i => i.Id == inspeccion.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.UpdatedAt, updatedAt), ct);
    }

    /// <summary>Devuelve cuántos hallazgos cerrados se dejaron sin cambios (solo el administrador los edita).</summary>
    private async Task<int> GuardarRelacionesAsync(Inspeccion inspeccion, InspeccionRecibida d, bool esAdmin, long? personalId, CancellationToken ct)
    {
        // 1. Áreas: se reemplazan.
        if (d.Areas is not null)
        {
            await db.InspeccionAreas.IgnoreQueryFilters().Where(a => a.InspeccionId == inspeccion.Id).ExecuteDeleteAsync(ct);
            foreach (var areaId in d.Areas)
                db.InspeccionAreas.Add(new InspeccionArea { LocalId = Guid.NewGuid().ToString(), InspeccionId = inspeccion.Id, AreaId = areaId });
        }

        // 2. Inspectores: se quitan los que ya no vienen y se actualizan o agregan los demás.
        if (d.Inspectores is not null)
        {
            var ids = d.Inspectores.Select(i => i.PersonalId).ToList();
            await db.InspeccionInspectores.IgnoreQueryFilters()
                .Where(x => x.InspeccionId == inspeccion.Id && !ids.Contains(x.PersonalId))
                .ExecuteDeleteAsync(ct);

            var actuales = await db.InspeccionInspectores.IgnoreQueryFilters()
                .Where(x => x.InspeccionId == inspeccion.Id).ToListAsync(ct);
            foreach (var recibido in d.Inspectores)
            {
                var inspector = actuales.FirstOrDefault(x => x.PersonalId == recibido.PersonalId);
                if (inspector is null)
                {
                    inspector = new InspeccionInspector { LocalId = Guid.NewGuid().ToString(), InspeccionId = inspeccion.Id, PersonalId = recibido.PersonalId };
                    db.InspeccionInspectores.Add(inspector);
                }
                inspector.DeletedAt = null;
                if (recibido.TraeFecha) inspector.FechaFirma = recibido.FechaFirma;
                if (recibido.TraeFirma) inspector.FirmaDigital = recibido.FirmaDigital;
            }
        }

        // 3. Hallazgos: se eliminan los que el usuario quitó y se actualizan o crean los demás.
        //    Un hallazgo cerrado no se modifica ni se elimina, salvo que lo haga el administrador.
        if (d.Resultados is null) return 0;

        var recibidos = d.Resultados.Select(r => r.LocalId).ToList();
        var quitados = db.ResultadosInspeccion.IgnoreQueryFilters()
            .Where(r => r.InspeccionId == inspeccion.Id && !recibidos.Contains(r.LocalId)
                && (esAdmin || r.Estado != Valores.Cerrado || r.DeletedAt != null));
        await db.ResultadoVisores.IgnoreQueryFilters().Where(v => quitados.Any(q => q.Id == v.ResultadoId)).ExecuteDeleteAsync(ct);
        await db.ResultadoResponsablesLevantamiento.IgnoreQueryFilters().Where(v => quitados.Any(q => q.Id == v.ResultadoId)).ExecuteDeleteAsync(ct);
        await db.ResultadoResponsables.IgnoreQueryFilters().Where(v => quitados.Any(q => q.Id == v.ResultadoId)).ExecuteDeleteAsync(ct);
        var eliminados = await quitados.ExecuteDeleteAsync(ct);
        if (eliminados > 0) log.LogInformation("Eliminados {Cantidad} hallazgos de la inspección {Id}", eliminados, inspeccion.Id);

        var existentes = await db.ResultadosInspeccion.IgnoreQueryFilters()
            .Where(r => r.InspeccionId == inspeccion.Id).ToDictionaryAsync(r => r.LocalId, ct);

        var bloqueados = 0;
        foreach (var h in d.Resultados)
        {
            existentes.TryGetValue(h.LocalId, out var resultado);
            if (resultado is null)
            {
                resultado = new ResultadoInspeccion { LocalId = h.LocalId, InspeccionId = inspeccion.Id };
                db.ResultadosInspeccion.Add(resultado);
                existentes[h.LocalId] = resultado;
            }
            else if (resultado.DeletedAt is null && resultado.Estado == Valores.Cerrado && !esAdmin)
            {
                bloqueados++;
                continue;
            }

            var eraCerrado = resultado.Id != 0 && resultado.DeletedAt is null && resultado.Estado == Valores.Cerrado;
            var fotoFinalAnterior = resultado.RegistroFotograficoFinal;
            resultado.DeletedAt = null;
            resultado.Descripcion = h.Descripcion;
            resultado.NivelRiesgo = h.NivelRiesgo;
            resultado.Estado = h.Estado;
            resultado.AccionTomar = h.AccionTomar;
            if (h.TraeFechaLimite) resultado.FechaLimite = h.FechaLimite;
            resultado.RegistroFotograficoInicial = await FotoAsync(h.FotoInicial, resultado.RegistroFotograficoInicial,
                "inspecciones/fotos_iniciales", "inicial_" + h.LocalId, ct);
            resultado.RegistroFotograficoFinal = await FotoAsync(h.FotoFinal, resultado.RegistroFotograficoFinal,
                "inspecciones/fotos_finales", "final_" + h.LocalId, ct);
            resultado.ResponsableId = h.ResponsableId;

            if (h.Estado == Valores.Cerrado && !eraCerrado)
            {
                // Cerrado en el momento: la foto final la tomó el inspector, que lo aprueba al guardar.
                resultado.FechaCierre = EstadosHallazgo.HoyLima();
                resultado.FotoFinalEstado = "aprobada";
                resultado.FotoFinalComentario = null;
                resultado.FotoFinalAprobadorId = personalId;
                resultado.FotoFinalAprobadaAt = DateTime.UtcNow;
            }
            else if (h.Estado == Valores.Abierto)
            {
                if (eraCerrado || resultado.RegistroFotograficoFinal != fotoFinalAnterior)
                {
                    // Reapertura (solo el administrador) o foto final nueva: la foto queda por revisar.
                    resultado.FotoFinalEstado = string.IsNullOrEmpty(resultado.RegistroFotograficoFinal) ? null : "pendiente";
                    resultado.FotoFinalAprobadorId = null;
                    resultado.FotoFinalAprobadaAt = null;
                }
                resultado.FechaCierre = null;
            }
            // Solo si la app los manda: una versión anterior de la app no los borra.
            if (h.TraeArea) resultado.AreaId = h.AreaId;
            if (h.TraeComentarios) resultado.Comentarios = h.Comentarios;
            resultado.Synced = true;
            resultado.SyncedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return bloqueados;
    }

    /// <summary>
    /// Base64 → se guarda como archivo nuevo. Texto → solo se acepta si ya era la foto de este
    /// hallazgo (si no, se conserva la actual). Vacío → se quita la foto, como en Laravel.
    /// </summary>
    private async Task<string?> FotoAsync(string? recibida, string? actual, string carpeta, string prefijo, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(recibida)) return null;
        if (FotoStorage.EsBase64(recibida)) return await fotos.GuardarAsync(recibida, carpeta, prefijo, ct) ?? actual;

        var ruta = FotoStorage.NormalizarRuta(recibida);
        if (ruta is not null && ruta == actual) return actual;

        log.LogWarning("Ruta de foto rechazada: no corresponde a este hallazgo");
        return actual;
    }

    private UnprocessableEntityObjectResult Rechazo(Dictionary<string, string[]> errores) =>
        UnprocessableEntity(new { success = false, errors = errores });
}

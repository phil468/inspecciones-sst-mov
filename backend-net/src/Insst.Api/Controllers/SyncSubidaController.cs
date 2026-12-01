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
        // Usuario desactivado que sube lo pendiente de su teléfono: solo se acepta lo registrado antes.
        DateTime? inactivoDesde = User.FindFirst(TokenAuthenticationHandler.ClaimInactivoDesde)?.Value is { } ticks
            ? new DateTime(long.Parse(ticks), DateTimeKind.Utc) : null;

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
                if (inactivoDesde is { } desde && Fechas.Utc(d.UpdatedAt ?? d.CreatedAt ?? DateTimeOffset.MaxValue) > desde.AddMinutes(5))
                {
                    conError.Add(new
                    {
                        local_id = d.LocalId,
                        message = $"Tu usuario fue desactivado el {EstadosHallazgo.Lima(desde):dd/MM/yyyy HH:mm}: este cambio es posterior y no se guardó.",
                        forbidden = true,
                    });
                    continue;
                }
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
                    // Solo se acepta la firma que le faltaba a quien sincroniza.
                    if (perfil != Perfil.Administrador && await EstaCerradaAsync(existente.Id, ct))
                    {
                        var firmas = await GuardarFirmasFaltantesAsync(existente, d, personalId, ct);
                        if (firmas.Count > 0)
                        {
                            await Auditoria.AgregarAsync(db, HttpContext, existente.Id, Auditoria.Acciones.Firmas, firmas, ct);
                            MarcarCambio(existente);
                            await GuardarConFechaAsync(existente, DateTime.UtcNow, ct);
                            sincronizados.Add(new { local_id = d.LocalId, server_id = existente.Id, version = existente.Version, message = "La inspección está cerrada: solo se guardó tu firma", parcial = true });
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
                    var antes = Cabecera.De(existente);
                    Copiar(ajustada, existente);
                    if (perfil == Perfil.Operador)
                        (existente.TipoInspeccion, existente.TipoInspeccionOtro, existente.VigenciaDesde, existente.VigenciaHasta) =
                            (tipoPrevio, otroPrevio, desdePrevio, hastaPrevio);
                    d = ajustada;
                    MarcarCambio(existente);
                    var cambios = await CompararCabeceraAsync(antes, Cabecera.De(existente), ct);
                    var bloqueados = await GuardarRelacionesAsync(existente, d, perfil == Perfil.Administrador, personalId, cambios, ct);
                    if (cambios.Count > 0)
                        await Auditoria.AgregarAsync(db, HttpContext, existente.Id, Auditoria.Acciones.Actualizada, cambios, ct);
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
                var alCrear = await CompararCabeceraAsync(Cabecera.Vacia, Cabecera.De(nueva), ct);
                await GuardarRelacionesAsync(nueva, d, perfil == Perfil.Administrador, personalId, alCrear, ct);
                await Auditoria.AgregarAsync(db, HttpContext, nueva.Id, Auditoria.Acciones.Creada, alCrear, ct);
                await GuardarConFechaAsync(nueva, d.UpdatedAt is { } up ? Fechas.Muro(up) : DateTime.UtcNow, ct);

                sincronizados.Add(new { local_id = d.LocalId, server_id = nueva.Id, version = nueva.Version, message = "Inspección sincronizada exitosamente" });
            }

            await tx.CommitAsync(ct);
        });
        if (sincronizados.Count > 0) await avisos.InspeccionesCambiaronAsync();

        var avisosCorreo = inactivoDesde is null ? await AplicarCorreosAsync(datos, ct) : [];

        return Ok(new
        {
            success = true,
            message = "Sincronización de inspecciones completada",
            data = new { sincronizados, duplicados = Array.Empty<object>(), errores = conError, avisos = avisosCorreo },
            summary = new
            {
                total_recibidos = datos.Count,
                sincronizados = sincronizados.Count,
                duplicados = 0,
                errores = conError.Count,
            },
        });
    }

    /// <summary>
    /// Correos escritos sin conexión al elegir a una persona: se guardan en su ficha y se crea o vincula su
    /// usuario, con las mismas reglas que en línea. Lo que no se puede aplicar vuelve como aviso.
    /// </summary>
    private async Task<List<object>> AplicarCorreosAsync(List<InspeccionRecibida> datos, CancellationToken ct)
    {
        var resultado = new List<object>();
        var correos = datos.SelectMany(d => d.Correos).DistinctBy(c => c.PersonalId).ToList();
        if (correos.Count == 0) return resultado;
        if (!User.TienePermiso("inspecciones.create") && !User.TienePermiso("inspecciones.update") && !User.TienePermiso("personal.update"))
            return resultado;

        var servicios = HttpContext.RequestServices;
        var dominio = servicios.GetRequiredService<Microsoft.Extensions.Options.IOptions<Services.Directorio.OpcionesDirectorio>>().Value.DominioCorporativo;
        foreach (var c in correos)
        {
            db.ChangeTracker.Clear();
            var personal = await db.Personal.FirstOrDefaultAsync(p => p.Id == c.PersonalId, ct);
            if (personal is null) continue;
            if (string.Equals(personal.CorreoEmpresa, c.Correo, StringComparison.OrdinalIgnoreCase)
                && await db.Users.AnyAsync(u => u.PersonalId == personal.Id && u.Email == c.Correo, ct))
                continue;

            string? problema = !System.Net.Mail.MailAddress.TryCreate(c.Correo, out _) ? "no es un correo válido" : null;
            if (problema is null)
            {
                try
                {
                    var r = await CuentasUsuario.VincularAsync(db, personal, c.Correo, forzar: false, dominio, ct);
                    if (r.ClaveTemporal is { } clave)
                        await CuentasUsuario.EnviarClaveTemporalAsync(
                            servicios.GetRequiredService<Services.Notificaciones.IEnvioCorreo>(),
                            servicios.GetRequiredService<Microsoft.Extensions.Options.IOptions<Services.Notificaciones.OpcionesCorreo>>().Value,
                            r.Usuario, clave,
                            servicios.GetRequiredService<Microsoft.Extensions.Options.IOptions<Services.Notificaciones.OpcionesNotificaciones>>().Value.FrontendUrl,
                            log, ct);
                    log.LogInformation("Correo del personal {PersonalId} aplicado al sincronizar ({Accion})", personal.Id, r.Accion);
                    continue;
                }
                catch (ConflictoCorreo conflicto)
                {
                    problema = $"ya es el usuario de {conflicto.PersonaActual ?? "otra persona"}";
                }
                catch (DbUpdateException ex)
                {
                    log.LogWarning(ex, "No se pudo aplicar el correo del personal {PersonalId}", personal.Id);
                    problema = "no se pudo guardar";
                }
            }
            resultado.Add(new
            {
                personal_id = c.PersonalId, correo = c.Correo,
                message = $"El correo {c.Correo} de {personal.Name} no se aplicó: {problema}.",
            });
        }
        return resultado;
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
        await Auditoria.AgregarAsync(db, HttpContext, inspeccion.Id, Auditoria.Acciones.Eliminada, null, ct);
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

    private sealed record InspectorRecibido(long PersonalId, bool TraeFecha, DateOnly? FechaFirma, bool TraeFirma, string? FirmaDigital)
    {
        /// <summary>"dibujada" (en el momento) o "guardada" (firma guardada reutilizada); queda en la auditoría.</summary>
        public string? FirmaOrigen { get; init; }
    }

    /// <summary>Correo que se escribió sin conexión para una persona: al sincronizar se le crea o vincula su usuario.</summary>
    private sealed record CorreoRecibido(long PersonalId, string Correo);

    private static string Origen(string? origen) => origen switch
    {
        "guardada" => " (firma guardada)",
        "dibujada" => " (dibujada en el momento)",
        _ => "",
    };

    /// <summary>
    /// TraeFechaLimite: la app la envió (aunque sea vacía). La fecha de cierre no se recibe: la pone
    /// el servidor al cerrar. Visores y responsables de levantamiento ya no se reciben.
    /// </summary>
    private sealed record HallazgoRecibido(
        string LocalId, string Descripcion, string NivelRiesgo, string Estado, string? AccionTomar,
        bool TraeFechaLimite, DateOnly? FechaLimite, string? FotoInicial, string? FotoFinal, long? ResponsableId,
        bool TraeArea, long? AreaId, bool TraeComentarios, string? Comentarios, Entrada Entrada);

    /// <summary>Responsable del registro: quien registra la inspección (persona, fecha y firma).</summary>
    private sealed record RegistroRecibido(long PersonalId, DateOnly? FechaFirma, bool TraeFirma, string? FirmaDigital)
    {
        public string? FirmaOrigen { get; init; }
    }

    private sealed record InspeccionRecibida(
        string LocalId, long? EmpresaId, long? AreaId, long? FundoId, string TipoInspeccion, string? TipoInspeccionOtro,
        DateTimeOffset? VigenciaDesde, DateTimeOffset? VigenciaHasta, string? RazonSocial, string? Ruc,
        string? Domicilio, string? ActividadEconomica, string? ZonaInspeccionada, string? NumeroRegistro,
        DateTimeOffset FechaHoraInspeccion, string? Comentario, string? Objetivo, string? DescripcionCausa,
        string? ConclusionesRecomendaciones, DateTimeOffset? CreatedAt, DateTimeOffset? UpdatedAt, long? Version,
        List<long>? Areas, List<InspectorRecibido>? Inspectores, List<HallazgoRecibido>? Resultados, Entrada Entrada)
    {
        /// <summary>Sede escrita a mano (opción «Otro»). Solo cuenta si no se eligió una sede del catálogo.</summary>
        public string? SedeOtro { get; init; }
        /// <summary>La app envió responsable_registro (null = quitarlo).</summary>
        public bool TraeRegistro { get; init; }
        public RegistroRecibido? Registro { get; init; }
        public List<CorreoRecibido> Correos { get; init; } = [];
    }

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
                    i.Tiene("firma_digital"), i.Texto("firma_digital"))
                { FirmaOrigen = i.Texto("firma_origen", max: 20) };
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

        RegistroRecibido? registro = null;
        var traeRegistro = e.Tiene("responsable_registro");
        if (traeRegistro && e.SubObjeto("responsable_registro") is { } reg)
        {
            var personal = reg.Entero("personal_id", requerido: true);
            var fecha = reg.Fecha("fecha_firma");
            if (personal is { } pid)
                registro = new RegistroRecibido(pid, fecha is { } f ? Fechas.Dia(f) : null,
                    reg.Tiene("firma_digital"), reg.Texto("firma_digital"))
                { FirmaOrigen = reg.Texto("firma_origen", max: 20) };
        }

        return new InspeccionRecibida(
            localId ?? "", empresaId, e.Entero("area_id"), e.Entero("fundo_id"), tipo ?? "Planeada",
            e.Texto("tipo_inspeccion_otro"), e.Fecha("vigencia_desde"), e.Fecha("vigencia_hasta"),
            e.Texto("razon_social", max: 250), e.Texto("ruc", max: 11), e.Texto("domicilio"),
            e.Texto("actividad_economica", max: 250), e.Texto("zona_inspeccionada"),
            e.Texto("numero_registro", max: 100),
            e.Fecha("fecha_hora_inspeccion", requerido: true) ?? default, e.Texto("comentario"), e.Texto("objetivo"),
            e.Texto("descripcion_causa"), e.Texto("conclusiones_recomendaciones"), e.Fecha("created_at"),
            e.Fecha("updated_at"), e.Entero("version"), areas, inspectores, resultados, e)
        {
            SedeOtro = e.Texto("sede_otro", max: 250)?.Trim(),
            TraeRegistro = traeRegistro,
            Registro = registro,
            Correos = e.Lista("correos_personal")?
                .Select(c => (Id: c.Entero("personal_id"), Correo: c.Texto("correo", max: 250)?.Trim().ToLowerInvariant()))
                .Where(c => c.Id is > 0 && !string.IsNullOrEmpty(c.Correo))
                .Select(c => new CorreoRecibido(c.Id!.Value, c.Correo!))
                .DistinctBy(c => c.PersonalId).ToList() ?? [],
        };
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
            .Concat((d.Resultados ?? []).Select(r => r.ResponsableId))
            .Append(d.Registro?.PersonalId));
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
            if (d.Registro is { } reg && !personal.Contains(reg.PersonalId))
                e.Error("responsable_registro.personal_id", "El responsable del registro no existe.");
            if (d.Registro is { TraeFirma: true, FirmaDigital: { Length: > 0 } firma } && FotoStorage.EsBase64(firma) && !FirmaValida(firma))
                e.Error("responsable_registro.firma_digital", "La firma no es una imagen válida.");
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

    /// <summary>
    /// En una inspección cerrada solo se guarda la firma propia de quien sincroniza (su ficha de personal),
    /// como inspector o responsable del registro, y solo si aún no había firmado. Las demás firmas no cambian.
    /// </summary>
    /// <returns>Una línea por firma agregada (para la auditoría).</returns>
    private async Task<List<string>> GuardarFirmasFaltantesAsync(Inspeccion inspeccion, InspeccionRecibida d, long? personalId,
        CancellationToken ct)
    {
        var agregadas = new List<string>();
        if (personalId is null) return agregadas;
        var recibidas = (d.Inspectores ?? [])
            .Where(i => i.TraeFirma && !string.IsNullOrEmpty(i.FirmaDigital) && i.PersonalId == personalId).ToList();
        if (recibidas.Count > 0)
        {
            var sinFirma = await db.InspeccionInspectores
                .Where(x => x.InspeccionId == inspeccion.Id && x.PersonalId == personalId
                    && (x.FirmaDigital == null || x.FirmaDigital == ""))
                .ToListAsync(ct);
            var nombres = await NombresAsync(sinFirma.Select(x => x.PersonalId), ct);
            foreach (var inspector in sinFirma)
            {
                var firma = recibidas.FirstOrDefault(r => r.PersonalId == inspector.PersonalId);
                if (firma is null) continue;
                inspector.FirmaDigital = firma.FirmaDigital;
                inspector.FechaFirma = firma.FechaFirma ?? EstadosHallazgo.HoyLima();
                agregadas.Add($"Firma del inspector {nombres.GetValueOrDefault(inspector.PersonalId, "#" + inspector.PersonalId)}{Origen(firma.FirmaOrigen)}");
            }
        }

        // También como responsable del registro, si es él y aún no firmó.
        if (d.Registro is { TraeFirma: true, FirmaDigital: { Length: > 0 } firmaRegistro } && d.Registro.PersonalId == personalId)
        {
            var registro = await db.ResponsablesRegistro.FirstOrDefaultAsync(x => x.InspeccionId == inspeccion.Id, ct);
            if (registro is not null && string.IsNullOrEmpty(registro.FirmaDigital) && registro.PersonalId == d.Registro.PersonalId)
            {
                registro.FirmaDigital = firmaRegistro;
                registro.FechaFirma = d.Registro.FechaFirma ?? EstadosHallazgo.HoyLima();
                agregadas.Add($"Firma del responsable del registro{Origen(d.Registro.FirmaOrigen)}");
            }
        }
        return agregadas;
    }

    // ---------------------------------------------------------------- Auditoría

    /// <summary>Datos de cabecera que se comparan para la auditoría.</summary>
    private sealed record Cabecera(
        long? EmpresaId, long? FundoId, string? SedeOtro, string? Tipo, string? TipoOtro, DateTime? VigenciaDesde,
        DateTime? VigenciaHasta, DateTime? Fecha, string? Objetivo, string? Causa, string? Conclusiones)
    {
        public static readonly Cabecera Vacia = new(null, null, null, null, null, null, null, null, null, null, null);

        public static Cabecera De(Inspeccion i) => new(i.EmpresaId, i.FundoId, i.SedeOtro, i.TipoInspeccion,
            i.TipoInspeccionOtro, i.VigenciaDesde, i.VigenciaHasta, i.FechaHoraInspeccion, i.Objetivo,
            i.DescripcionCausa, i.ConclusionesRecomendaciones);
    }

    private async Task<List<string>> CompararCabeceraAsync(Cabecera a, Cabecera d, CancellationToken ct)
    {
        var cambios = new List<string>();
        if (a.EmpresaId != d.EmpresaId)
        {
            var ids = new[] { a.EmpresaId, d.EmpresaId }.Where(x => x is not null).Select(x => x!.Value).ToList();
            var empresas = await db.Empresas.IgnoreQueryFilters().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name, ct);
            Auditoria.Comparar(cambios, "Empresa", a.EmpresaId is { } x ? empresas.GetValueOrDefault(x) : null,
                d.EmpresaId is { } y ? empresas.GetValueOrDefault(y) : null);
        }
        if (a.FundoId != d.FundoId || a.SedeOtro != d.SedeOtro)
        {
            var ids = new[] { a.FundoId, d.FundoId }.Where(x => x is not null).Select(x => x!.Value).ToList();
            var sedes = await db.Fundos.IgnoreQueryFilters().Where(f => ids.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Nombre, ct);
            string? Sede(long? id, string? otro) => id is { } v ? sedes.GetValueOrDefault(v) : otro is null ? null : $"{otro} (escrita)";
            Auditoria.Comparar(cambios, "Sede", Sede(a.FundoId, a.SedeOtro), Sede(d.FundoId, d.SedeOtro));
        }
        Auditoria.Comparar(cambios, "Tipo", a.Tipo, d.Tipo);
        Auditoria.Comparar(cambios, "Tipo (otro)", a.TipoOtro, d.TipoOtro);
        Auditoria.Comparar(cambios, "Vigencia desde", a.VigenciaDesde, d.VigenciaDesde);
        Auditoria.Comparar(cambios, "Vigencia hasta", a.VigenciaHasta, d.VigenciaHasta);
        Auditoria.Comparar(cambios, "Fecha de inspección", a.Fecha, d.Fecha);
        Auditoria.Comparar(cambios, "Objetivo", a.Objetivo, d.Objetivo);
        Auditoria.Comparar(cambios, "Descripción de la causa", a.Causa, d.Causa);
        Auditoria.Comparar(cambios, "Conclusiones", a.Conclusiones, d.Conclusiones);
        // Al crear: «Campo: valor», sin los campos vacíos.
        if (a == Cabecera.Vacia)
            return cambios.Where(c => !c.EndsWith("→ (vacío)", StringComparison.Ordinal))
                .Select(c => c.Replace(": (vacío) → ", ": ")).ToList();
        return cambios;
    }

    private async Task<Dictionary<long, string>> NombresAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var lista = ids.Distinct().ToList();
        if (lista.Count == 0) return [];
        var personas = await db.Personal.IgnoreQueryFilters().Where(p => lista.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.Nombres, p.ApellidoPaterno, p.ApellidoMaterno }).ToListAsync(ct);
        return personas.ToDictionary(p => p.Id, p =>
        {
            var nombre = string.Join(' ', new[] { p.Nombres, p.ApellidoPaterno, p.ApellidoMaterno }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return nombre.Length > 0 ? nombre : p.Name ?? $"#{p.Id}";
        });
    }

    /// <summary>Firma en base64: imagen PNG, JPEG o WebP de tamaño razonable.</summary>
    private static bool FirmaValida(string base64) => MiFirmaController.EsImagen(base64);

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
        i.SedeOtro = d.FundoId is null && !string.IsNullOrWhiteSpace(d.SedeOtro) ? d.SedeOtro : null;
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
    /// <param name="cambios">Recibe una línea por cambio, para la auditoría.</param>
    private async Task<int> GuardarRelacionesAsync(Inspeccion inspeccion, InspeccionRecibida d, bool esAdmin, long? personalId,
        List<string> cambios, CancellationToken ct)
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
            var previos = await db.InspeccionInspectores.Where(x => x.InspeccionId == inspeccion.Id)
                .Select(x => new { x.PersonalId, x.FirmaDigital }).ToListAsync(ct);
            var nombres = await NombresAsync(ids.Concat(previos.Select(p => p.PersonalId)), ct);
            string Nombre(long id) => nombres.GetValueOrDefault(id, "#" + id);
            foreach (var quitado in previos.Where(p => !ids.Contains(p.PersonalId)))
                cambios.Add($"Inspector quitado: {Nombre(quitado.PersonalId)}");
            foreach (var recibido in d.Inspectores)
            {
                var previo = previos.FirstOrDefault(p => p.PersonalId == recibido.PersonalId);
                if (previo is null) cambios.Add($"Inspector: {Nombre(recibido.PersonalId)}");
                if (recibido.TraeFirma && !string.IsNullOrEmpty(recibido.FirmaDigital) && recibido.FirmaDigital != previo?.FirmaDigital)
                    cambios.Add($"Firma del inspector {Nombre(recibido.PersonalId)}{Origen(recibido.FirmaOrigen)}");
                else if (recibido.TraeFirma && string.IsNullOrEmpty(recibido.FirmaDigital) && !string.IsNullOrEmpty(previo?.FirmaDigital))
                    cambios.Add($"Firma del inspector {Nombre(recibido.PersonalId)} borrada");
            }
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

        // 3. Responsable del registro (uno por inspección).
        if (d.TraeRegistro)
        {
            var registro = await db.ResponsablesRegistro.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.InspeccionId == inspeccion.Id, ct);
            if (d.Registro is null)
            {
                if (registro is { DeletedAt: null })
                {
                    db.ResponsablesRegistro.Remove(registro);
                    cambios.Add("Responsable del registro quitado");
                }
            }
            else
            {
                if (registro is null)
                {
                    registro = new ResponsableRegistro { LocalId = Guid.NewGuid().ToString(), InspeccionId = inspeccion.Id };
                    db.ResponsablesRegistro.Add(registro);
                }
                if (registro.PersonalId != d.Registro.PersonalId || registro.DeletedAt is not null)
                {
                    var nombres = await NombresAsync([d.Registro.PersonalId], ct);
                    cambios.Add($"Responsable del registro: {nombres.GetValueOrDefault(d.Registro.PersonalId)}");
                }
                registro.DeletedAt = null;
                registro.PersonalId = d.Registro.PersonalId;
                if (d.Registro.TraeFirma)
                {
                    var nueva = string.IsNullOrEmpty(d.Registro.FirmaDigital) ? null : d.Registro.FirmaDigital;
                    if (nueva != registro.FirmaDigital)
                        cambios.Add(nueva is null ? "Firma del responsable del registro borrada" : $"Firma del responsable del registro{Origen(d.Registro.FirmaOrigen)}");
                    registro.FirmaDigital = nueva;
                    registro.FechaFirma = nueva is null ? null : d.Registro.FechaFirma ?? EstadosHallazgo.HoyLima();
                }
            }
        }

        // 4. Hallazgos: se eliminan los que el usuario quitó y se actualizan o crean los demás.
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
        if (eliminados > 0)
        {
            log.LogInformation("Eliminados {Cantidad} hallazgos de la inspección {Id}", eliminados, inspeccion.Id);
            cambios.Add($"{eliminados} hallazgo(s) eliminado(s)");
        }

        var existentes = await db.ResultadosInspeccion.IgnoreQueryFilters()
            .Where(r => r.InspeccionId == inspeccion.Id).ToDictionaryAsync(r => r.LocalId, ct);

        var bloqueados = 0;
        var numero = 0;
        foreach (var h in d.Resultados)
        {
            numero++;
            existentes.TryGetValue(h.LocalId, out var resultado);
            var esNuevo = resultado is null || resultado.DeletedAt is not null;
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
            var previo = esNuevo ? null : new
            {
                resultado.Descripcion, resultado.NivelRiesgo, resultado.Estado, resultado.AccionTomar, resultado.FechaLimite,
                resultado.ResponsableId, resultado.AreaId, resultado.Comentarios, resultado.RegistroFotograficoInicial,
            };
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

            var etiqueta = $"Hallazgo #{numero}";
            if (previo is null)
            {
                cambios.Add($"{etiqueta} agregado ({h.NivelRiesgo}, {h.Estado}): {Auditoria.Valor(h.Descripcion)}");
            }
            else
            {
                Auditoria.Comparar(cambios, $"{etiqueta} · estado", previo.Estado, resultado.Estado);
                Auditoria.Comparar(cambios, $"{etiqueta} · descripción", previo.Descripcion, resultado.Descripcion);
                Auditoria.Comparar(cambios, $"{etiqueta} · nivel de riesgo", previo.NivelRiesgo, resultado.NivelRiesgo);
                Auditoria.Comparar(cambios, $"{etiqueta} · acción", previo.AccionTomar, resultado.AccionTomar);
                Auditoria.Comparar(cambios, $"{etiqueta} · fecha límite", previo.FechaLimite, resultado.FechaLimite);
                Auditoria.Comparar(cambios, $"{etiqueta} · comentarios", previo.Comentarios, resultado.Comentarios);
                if (previo.ResponsableId != resultado.ResponsableId)
                {
                    var nombres = await NombresAsync(new[] { previo.ResponsableId, resultado.ResponsableId }
                        .Where(x => x is not null).Select(x => x!.Value), ct);
                    Auditoria.Comparar(cambios, $"{etiqueta} · responsable",
                        previo.ResponsableId is { } x ? nombres.GetValueOrDefault(x) : null,
                        resultado.ResponsableId is { } y ? nombres.GetValueOrDefault(y) : null);
                }
                if (previo.AreaId != resultado.AreaId) cambios.Add($"{etiqueta} · área cambiada");
                if (previo.RegistroFotograficoInicial != resultado.RegistroFotograficoInicial) cambios.Add($"{etiqueta} · foto inicial cambiada");
            }
            if (fotoFinalAnterior != resultado.RegistroFotograficoFinal && !string.IsNullOrEmpty(resultado.RegistroFotograficoFinal))
                cambios.Add($"{etiqueta} · foto final agregada");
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

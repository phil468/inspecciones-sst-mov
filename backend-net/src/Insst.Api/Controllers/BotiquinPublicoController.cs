using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Directorio;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Controllers;

/// <summary>
/// Formulario público de uso de botiquín (lo que abre el QR), sin iniciar sesión. Quien lo llena se
/// identifica con su DNI. Solo devuelve lo mínimo: el botiquín, sus insumos y, de la persona, el
/// primer nombre y la inicial del apellido. Todas las rutas tienen límite de peticiones por IP.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/v1/publico/botiquines/{codigo}")]
public class BotiquinPublicoController(AppDbContext db, DirectorioPersonal directorio, CatalogosDelDirectorio catalogos,
    IOptions<OpcionesDirectorio> opcionesDirectorio, ILogger<BotiquinPublicoController> log) : ControllerBase
{
    public const string LimiteConsulta = "botiquin-publico-consulta";
    public const string LimiteDni = "botiquin-publico-dni";
    public const string LimiteRegistro = "botiquin-publico-registro";
    /// <summary>Registros que acepta una misma persona en 24 horas.</summary>
    public const int MaximoPorPersona = 10;
    public const int CantidadMaxima = 500;

    private const string DniNoEncontrado = "No encontramos ese DNI en el personal. Revísalo o avisa a SST.";

    private Task<Botiquin?> BuscarAsync(string codigo, CancellationToken ct)
    {
        var limpio = codigo.Trim().ToUpperInvariant();
        return db.Botiquines.AsNoTracking().Include(b => b.Fundo).Include(b => b.Area)
            .FirstOrDefaultAsync(b => b.Codigo == limpio && b.Activo, ct);
    }

    /// <summary>
    /// Quien llena el formulario: primero el personal registrado en la app y, si no está, el directorio
    /// de toda la empresa (base general del .31). Lo encontrado en el directorio se registra en la app
    /// recién al guardar el uso (<see cref="RegistrarDelDirectorioAsync"/>).
    /// </summary>
    private async Task<(Personal? Local, FilaDirectorio? Directorio)> PersonaAsync(string? dni, CancellationToken ct)
    {
        dni = dni?.Trim();
        if (dni is null || dni.Length is < 8 or > 12 || !dni.All(char.IsAsciiLetterOrDigit)) return (null, null);
        var clave = TextoBusqueda.ClaveDocumento(dni);
        if (clave.Length == 0) return (null, null);

        // Se compara sin ceros a la izquierda: "00469781" y "469781" son el mismo documento.
        var candidatos = await db.Personal.AsNoTracking()
            .Where(p => p.Dni != null && p.Dni.EndsWith(clave) && p.Cesado == 0 && p.Estado == 1).ToListAsync(ct);
        var local = candidatos.Where(p => TextoBusqueda.ClaveDocumento(p.Dni) == clave).OrderBy(p => p.Id).FirstOrDefault();
        if (local is not null) return (local, null);

        if (!directorio.Configurado) return (null, null);
        var datos = await directorio.ObtenerAsync(ct);
        return (null, datos.Vigentes.FirstOrDefault(f => TextoBusqueda.ClaveDocumento(f.Documento) == clave));
    }

    /// <summary>
    /// Registra en la app (o restaura, si se había borrado o cesado) a la persona del directorio, con los
    /// mismos datos que usa Nuevo Personal: nombre, DNI, correo corporativo, cargo, área y sede.
    /// </summary>
    private async Task<Personal> RegistrarDelDirectorioAsync(FilaDirectorio fila, CancellationToken ct)
    {
        var personal = await FichaDelDirectorio.RegistrarAsync(db, catalogos, opcionesDirectorio.Value, fila, ct);
        log.LogInformation("Personal {PersonalId} registrado desde el directorio al usar un botiquín", personal.Id);
        return personal;
    }

    /// <summary>«Juan P.»: lo justo para que la persona confirme que es ella.</summary>
    private static string NombreCorto(string? nombres, string? apellidoPaterno)
    {
        var nombre = nombres?.Trim().Split(' ')[0] ?? "";
        var apellido = apellidoPaterno?.Trim();
        return string.IsNullOrEmpty(apellido) ? nombre : $"{nombre} {apellido[0]}.";
    }

    private static string NombreCorto(Personal p) =>
        NombreCorto(string.IsNullOrWhiteSpace(p.Nombres) ? p.Name : p.Nombres, p.ApellidoPaterno);

    private ObjectResult DirectorioNoDisponible() => StatusCode(StatusCodes.Status503ServiceUnavailable, new
    {
        success = false,
        message = "No pudimos comprobar el DNI en este momento. Inténtalo en unos minutos o avisa a SST.",
    });

    private NotFoundObjectResult NoEncontrado(string message) => NotFound(new { success = false, message });

    [HttpGet]
    [EnableRateLimiting(LimiteConsulta)]
    public async Task<IActionResult> Ver(string codigo, CancellationToken ct)
    {
        var b = await BuscarAsync(codigo, ct);
        if (b is null) return NoEncontrado("Este botiquín no existe o ya no está en uso.");
        var insumos = await db.BotiquinInsumos.AsNoTracking().Where(i => i.Tipo == b.Tipo && i.Activo)
            .OrderBy(i => i.Orden).Select(i => new { i.Id, i.Nombre, i.Unidad, i.Presentacion }).ToListAsync(ct);
        return Ok(new { success = true, data = new { b.Id, b.Codigo, b.Tipo, Descripcion = BotiquinMapa.Descripcion(b), insumos } });
    }

    /// <summary>Cuerpo: dni. Va en el cuerpo para que no quede en los registros del servidor.</summary>
    [HttpPost("persona")]
    [EnableRateLimiting(LimiteDni)]
    [RequestSizeLimit(2_000)]
    public async Task<IActionResult> Persona(string codigo, [FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var dni = new Entrada(cuerpo, "", []).Texto("dni", max: 12);
        if (await BuscarAsync(codigo, ct) is null) return NoEncontrado("Este botiquín no existe o ya no está en uso.");
        (Personal? Local, FilaDirectorio? Directorio) p;
        try { p = await PersonaAsync(dni, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No se pudo leer el directorio de personal para el formulario de botiquín");
            return DirectorioNoDisponible();
        }
        var nombre = p.Local is { } l ? NombreCorto(l)
            : p.Directorio is { } f ? NombreCorto(f.Nombres, f.ApellidoPaterno) : null;
        return nombre is null ? NoEncontrado(DniNoEncontrado) : Ok(new { success = true, data = new { nombre } });
    }

    /// <summary>Registra el uso: dni, items [{insumo_id, cantidad}] y descripcion. Queda pendiente de validar.</summary>
    [HttpPost("usos")]
    [EnableRateLimiting(LimiteRegistro)]
    [RequestSizeLimit(20_000)]
    public async Task<IActionResult> Registrar(string codigo, [FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var b = await BuscarAsync(codigo, ct);
        if (b is null) return NoEncontrado("Este botiquín no existe o ya no está en uso.");

        var errores = new Dictionary<string, string[]>();
        var e = new Entrada(cuerpo, "", errores);
        var dni = e.Texto("dni", requerido: true, max: 12);
        var descripcion = e.Texto("descripcion", max: 1000)?.Trim();
        if (descripcion is null || descripcion.Length < 5) e.Error("descripcion", "Cuenta brevemente para qué se usó.");

        var catalogo = await db.BotiquinInsumos.AsNoTracking().Where(i => i.Tipo == b.Tipo && i.Activo)
            .ToDictionaryAsync(i => i.Id, ct);
        var items = new Dictionary<long, BotiquinUsoItem>();
        foreach (var x in e.Lista("items") ?? [])
        {
            var id = x.Entero("insumo_id", requerido: true);
            var cantidad = x.Entero("cantidad", requerido: true);
            if (id is null || cantidad is null) continue;
            if (!catalogo.TryGetValue(id.Value, out var insumo)) { x.Error("insumo_id", "Un insumo no pertenece a este botiquín."); continue; }
            if (cantidad is < 1 or > CantidadMaxima) { x.Error("cantidad", $"La cantidad de «{insumo.Nombre}» no es válida."); continue; }
            if (!items.TryAdd(id.Value, new BotiquinUsoItem { InsumoId = id, NombreInsumo = insumo.Nombre, Cantidad = (int)cantidad.Value }))
                x.Error("insumo_id", $"«{insumo.Nombre}» está repetido.");
        }
        if (items.Count == 0 && errores.Count == 0) e.Error("items", "Indica al menos un insumo usado.");
        if (errores.Count > 0)
            return UnprocessableEntity(new { success = false, errors = errores.ToDictionary(x => x.Key.TrimStart('.'), x => x.Value) });

        (Personal? Local, FilaDirectorio? Directorio) encontrada;
        try { encontrada = await PersonaAsync(dni, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No se pudo leer el directorio de personal para el formulario de botiquín");
            return DirectorioNoDisponible();
        }
        var persona = encontrada.Local
            ?? (encontrada.Directorio is { } fila ? await RegistrarDelDirectorioAsync(fila, ct) : null);
        if (persona is null) return NoEncontrado(DniNoEncontrado);

        var ahora = DateTime.UtcNow;
        var recientes = await db.BotiquinUsos.AsNoTracking().Include(u => u.Items)
            .Where(u => u.PersonalId == persona.Id && u.CreatedAt > ahora.AddDays(-1)).ToListAsync(ct);
        // Doble toque o reintento por mala señal: el mismo registro no se guarda dos veces.
        if (recientes.Any(u => u.BotiquinId == b.Id && u.Descripcion == descripcion && u.CreatedAt > ahora.AddMinutes(-5)
                && u.Items.Count == items.Count
                && u.Items.All(i => items.TryGetValue(i.InsumoId ?? 0, out var n) && n.Cantidad == i.Cantidad)))
            return Ok(new { success = true, message = "Uso registrado. SST lo revisará." });
        if (recientes.Count >= MaximoPorPersona)
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { success = false, message = "Ya registraste varios usos hoy. Avisa a SST si necesitas registrar más." });

        db.BotiquinUsos.Add(new BotiquinUso
        {
            BotiquinId = b.Id, PersonalId = persona.Id, Descripcion = descripcion!, Items = [.. items.Values],
            Ip = HttpContext.Connection.RemoteIpAddress?.ToString(),
        });
        await db.SaveChangesAsync(ct);
        log.LogInformation("Uso del botiquín {Codigo} registrado por la persona {Personal}", b.Codigo, persona.Id);
        return StatusCode(StatusCodes.Status201Created, new { success = true, message = "Uso registrado. SST lo revisará." });
    }
}

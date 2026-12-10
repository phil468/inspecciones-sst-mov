using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>
/// Formulario público de uso de botiquín (lo que abre el QR), sin iniciar sesión. Quien lo llena se
/// identifica con su DNI. Solo devuelve lo mínimo: el botiquín, sus insumos y, de la persona, el
/// primer nombre y la inicial del apellido. Todas las rutas tienen límite de peticiones por IP.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/v1/publico/botiquines/{codigo}")]
public class BotiquinPublicoController(AppDbContext db, ILogger<BotiquinPublicoController> log) : ControllerBase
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

    private async Task<Personal?> PersonaAsync(string? dni, CancellationToken ct)
    {
        dni = dni?.Trim();
        if (dni is null || dni.Length is < 8 or > 12 || !dni.All(char.IsAsciiLetterOrDigit)) return null;
        return await db.Personal.AsNoTracking().Where(p => p.Dni == dni && p.Cesado == 0 && p.Estado == 1)
            .OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
    }

    /// <summary>«Juan P.»: lo justo para que la persona confirme que es ella.</summary>
    private static string NombreCorto(Personal p)
    {
        var nombre = (string.IsNullOrWhiteSpace(p.Nombres) ? p.Name : p.Nombres)?.Trim().Split(' ')[0] ?? "";
        var apellido = p.ApellidoPaterno?.Trim();
        return string.IsNullOrEmpty(apellido) ? nombre : $"{nombre} {apellido[0]}.";
    }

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
        var p = await PersonaAsync(dni, ct);
        return p is null ? NoEncontrado(DniNoEncontrado) : Ok(new { success = true, data = new { nombre = NombreCorto(p) } });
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

        var persona = await PersonaAsync(dni, ct);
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

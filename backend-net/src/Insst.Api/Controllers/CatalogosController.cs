using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>
/// Pantallas de mantenimiento de empresas, áreas, sedes, campañas y cargos. Mismas rutas y JSON
/// que Laravel. Leer basta con estar autenticado (la app los usa en formularios); crear, editar y
/// borrar piden recurso.create, recurso.update y recurso.delete, sin el permiso ".manage".
///
/// Corregido respecto a Laravel: las claves foráneas deben apuntar a registros no borrados, los
/// largos se validan contra la columna real (antes un texto largo daba error 500), una campaña
/// editada no puede terminar antes de empezar y un cargo no puede reportarse a sí mismo.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1")]
public abstract class CatalogoControllerBase(AppDbContext db) : ControllerBase
{
    protected AppDbContext Db { get; } = db;

    /// <summary>Como $request->boolean() de Laravel: "1", "true", "on" o "yes" es verdadero.</summary>
    protected bool Consulta(string nombre, bool porDefecto)
    {
        if (!Request.Query.TryGetValue(nombre, out var valor)) return porDefecto;
        return valor.ToString().ToLowerInvariant() is "1" or "true" or "on" or "yes";
    }

    protected static (Entrada Entrada, Dictionary<string, string[]> Errores) Leer(JsonElement cuerpo)
    {
        var errores = new Dictionary<string, string[]>();
        return (new Entrada(cuerpo, "", errores), errores);
    }

    protected static Dictionary<string, string[]> Limpios(Dictionary<string, string[]> errores) =>
        errores.ToDictionary(e => e.Key.TrimStart('.'), e => e.Value);

    protected UnprocessableEntityObjectResult Invalido(Dictionary<string, string[]> errores) =>
        UnprocessableEntity(new { success = false, errors = Limpios(errores) });

    protected NotFoundObjectResult NoEncontrado(string mensaje) => NotFound(new { success = false, message = mensaje });

    /// <summary>Comprueba que la clave foránea apunte a un registro vigente (regla exists de Laravel).</summary>
    protected static async Task Existe<T>(Entrada e, string campo, long? id, IQueryable<T> tabla, CancellationToken ct)
        where T : EntidadBase
    {
        if (id is { } valor && !await tabla.AnyAsync(x => x.Id == valor, ct))
            e.Error(campo, $"El campo {campo} seleccionado no es válido.");
    }
}

public class EmpresasController(AppDbContext db) : CatalogoControllerBase(db)
{
    [HttpGet("empresas")]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        var q = Db.Empresas.AsNoTracking();
        if (Consulta("solo_activas", true)) q = q.Where(e => e.Activo);
        var data = await q.OrderBy(e => e.Name).ThenBy(e => e.Id).ToListAsync(ct);
        return Ok(new { success = true, data = data.Select(Catalogo.Empresa) });
    }

    [HttpGet("empresas/{id:long}")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var e = await Db.Empresas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return NoEncontrado("Empresa no encontrada");
        var areas = await Db.Areas.AsNoTracking().Where(a => a.EmpresaId == id).OrderBy(a => a.Id).ToListAsync(ct);
        return Ok(new
        {
            success = true,
            data = new EmpresaConAreas(e.Id, e.Name, e.RazonSocial, e.Ruc, e.Domicilio, e.ActividadEconomica,
                e.IdempresaNisira, e.Activo, e.CreatedAt, e.UpdatedAt, e.DeletedAt,
                areas.Select(Catalogo.AreaSimple).ToList()),
        });
    }

    [HttpPost("empresas")]
    [RequierePermiso("empresas.create")]
    public Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(null, cuerpo, ct);

    [HttpPut("empresas/{id:long}")]
    [RequierePermiso("empresas.update")]
    public Task<IActionResult> Editar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(id, cuerpo, ct);

    private async Task<IActionResult> Guardar(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var empresa = id is null ? new Empresa() : await Db.Empresas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (empresa is null) return NoEncontrado("Empresa no encontrada");
        var nueva = id is null;

        var (e, errores) = Leer(cuerpo);
        if (nueva || e.Tiene("name")) empresa.Name = e.Texto("name", requerido: true, max: 100) ?? empresa.Name;
        if (nueva || e.Tiene("razon_social")) empresa.RazonSocial = e.Texto("razon_social", max: 250);
        if (nueva || e.Tiene("ruc")) empresa.Ruc = e.Texto("ruc", max: 11);
        if (nueva || e.Tiene("domicilio")) empresa.Domicilio = e.Texto("domicilio", max: 255);
        if (nueva || e.Tiene("actividad_economica")) empresa.ActividadEconomica = e.Texto("actividad_economica", max: 250);
        if (e.Tiene("activo")) empresa.Activo = e.Booleano("activo") ?? empresa.Activo;
        if (errores.Count > 0) return Invalido(errores);

        if (nueva) Db.Empresas.Add(empresa);
        await Db.SaveChangesAsync(ct);
        var data = Catalogo.Empresa(empresa);
        return nueva
            ? StatusCode(StatusCodes.Status201Created, new { success = true, message = "Empresa creada exitosamente", data })
            : Ok(new { success = true, message = "Empresa actualizada exitosamente", data });
    }

    [HttpDelete("empresas/{id:long}")]
    [RequierePermiso("empresas.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var empresa = await Db.Empresas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (empresa is null) return NoEncontrado("Empresa no encontrada");
        empresa.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Empresa eliminada exitosamente" });
    }
}

public class AreasController(AppDbContext db) : CatalogoControllerBase(db)
{
    [HttpGet("areas")]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        var q = Db.Areas.AsNoTracking().Include(a => a.Empresa).AsQueryable();
        if (Consulta("solo_activas", true)) q = q.Where(a => a.Activo);
        var empresa = Request.Query["empresa_id"].ToString();
        if (empresa.Length > 0)
        {
            if (!long.TryParse(empresa, out var empresaId)) return Ok(new { success = true, data = Array.Empty<object>() });
            q = q.Where(a => a.EmpresaId == empresaId);
        }
        var data = await q.OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);
        return Ok(new
        {
            success = true,
            data = data.Select(a => Catalogo.Area(a, a.Empresa is null ? null : new IdNombre(a.Empresa.Id, a.Empresa.Name))),
        });
    }

    [HttpGet("areas/{id:long}")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var a = await Db.Areas.AsNoTracking().Include(x => x.Empresa).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NoEncontrado("Área no encontrada");
        return Ok(new { success = true, data = Catalogo.Area(a, a.Empresa is null ? null : Catalogo.Empresa(a.Empresa)) });
    }

    [HttpPost("areas")]
    [RequierePermiso("areas.create")]
    public Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(null, cuerpo, ct);

    [HttpPut("areas/{id:long}")]
    [RequierePermiso("areas.update")]
    public Task<IActionResult> Editar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(id, cuerpo, ct);

    private async Task<IActionResult> Guardar(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var area = id is null ? new Area() : await Db.Areas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (area is null) return NoEncontrado("Área no encontrada");
        var nueva = id is null;

        var (e, errores) = Leer(cuerpo);
        if (nueva || e.Tiene("empresa_id"))
        {
            var empresaId = e.Entero("empresa_id", requerido: true);
            await Existe(e, "empresa_id", empresaId, Db.Empresas, ct);
            if (empresaId is { } valor) area.EmpresaId = valor;
        }
        if (nueva || e.Tiene("name")) area.Name = e.Texto("name", requerido: true, max: 250) ?? area.Name;
        if (nueva || e.Tiene("centro_costo")) area.CentroCosto = e.Texto("centro_costo", max: 250);
        if (e.Tiene("activo")) area.Activo = e.Booleano("activo") ?? area.Activo;
        if (errores.Count > 0) return Invalido(errores);

        if (nueva) Db.Areas.Add(area);
        await Db.SaveChangesAsync(ct);
        var empresa = await Db.Empresas.AsNoTracking().Where(x => x.Id == area.EmpresaId)
            .Select(x => new IdNombre(x.Id, x.Name)).FirstOrDefaultAsync(ct);
        var data = Catalogo.Area(area, empresa);
        return nueva
            ? StatusCode(StatusCodes.Status201Created, new { success = true, message = "Área creada exitosamente", data })
            : Ok(new { success = true, message = "Área actualizada exitosamente", data });
    }

    [HttpDelete("areas/{id:long}")]
    [RequierePermiso("areas.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var area = await Db.Areas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (area is null) return NoEncontrado("Área no encontrada");
        area.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Área eliminada exitosamente" });
    }
}

/// <summary>Sedes (en la base, fundos). El Supervisor solo las ve.</summary>
public class FundosController(AppDbContext db) : CatalogoControllerBase(db)
{
    [HttpGet("fundos")]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        var q = Db.Fundos.AsNoTracking();
        if (Consulta("solo_activos", true)) q = q.Where(f => f.Activo);
        var data = await q.OrderBy(f => f.Nombre).ThenBy(f => f.Id).ToListAsync(ct);
        return Ok(new { success = true, data = data.Select(Catalogo.Fundo) });
    }

    [HttpGet("fundos/{id:long}")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var f = await Db.Fundos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return f is null ? NoEncontrado("Sede no encontrada") : Ok(new { success = true, data = Catalogo.Fundo(f) });
    }

    [HttpPost("fundos")]
    [RequierePermiso("fundos.create")]
    public Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(null, cuerpo, ct);

    [HttpPut("fundos/{id:long}")]
    [RequierePermiso("fundos.update")]
    public Task<IActionResult> Editar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(id, cuerpo, ct);

    private async Task<IActionResult> Guardar(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var fundo = id is null ? new Fundo() : await Db.Fundos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (fundo is null) return NoEncontrado("Sede no encontrada");
        var nueva = id is null;

        var (e, errores) = Leer(cuerpo);
        if (nueva || e.Tiene("nombre")) fundo.Nombre = e.Texto("nombre", requerido: true, max: 255) ?? fundo.Nombre;
        if (nueva || e.Tiene("ubicacion")) fundo.Ubicacion = e.Texto("ubicacion", max: 255);
        if (nueva || e.Tiene("numero_trabajadores"))
        {
            var n = e.Entero("numero_trabajadores");
            if (n is < 0 or > 1_000_000) e.Error("numero_trabajadores", "El número de trabajadores no es válido.");
            else fundo.NumeroTrabajadores = (int?)n;
        }
        if (e.Tiene("activo")) fundo.Activo = e.Booleano("activo") ?? fundo.Activo;
        if (errores.Count > 0) return Invalido(errores);

        if (nueva) Db.Fundos.Add(fundo);
        await Db.SaveChangesAsync(ct);
        var data = Catalogo.Fundo(fundo);
        return nueva
            ? StatusCode(StatusCodes.Status201Created, new { success = true, message = "Sede creada exitosamente", data })
            : Ok(new { success = true, message = "Sede actualizada exitosamente", data });
    }

    [HttpDelete("fundos/{id:long}")]
    [RequierePermiso("fundos.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var fundo = await Db.Fundos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (fundo is null) return NoEncontrado("Sede no encontrada");
        fundo.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Sede eliminada exitosamente" });
    }
}

/// <summary>Campañas. El Supervisor solo las ve.</summary>
public class CampaniasController(AppDbContext db) : CatalogoControllerBase(db)
{
    [HttpGet("campanias")]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        var q = Db.Campanias.AsNoTracking();
        if (Consulta("solo_activas", true)) q = q.Where(c => c.Activo);
        var data = await q.OrderByDescending(c => c.AnioInicio).ThenBy(c => c.Id).ToListAsync(ct);
        return Ok(new { success = true, data = data.Select(Catalogo.Campania) });
    }

    [HttpGet("campanias/{id:long}")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var c = await Db.Campanias.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is null ? NoEncontrado("Campaña no encontrada") : Ok(new { success = true, data = Catalogo.Campania(c) });
    }

    [HttpPost("campanias")]
    [RequierePermiso("campanias.create")]
    public Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(null, cuerpo, ct);

    [HttpPut("campanias/{id:long}")]
    [RequierePermiso("campanias.update")]
    public Task<IActionResult> Editar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(id, cuerpo, ct);

    private async Task<IActionResult> Guardar(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var campania = id is null ? new Campania() : await Db.Campanias.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (campania is null) return NoEncontrado("Campaña no encontrada");
        var nueva = id is null;

        var (e, errores) = Leer(cuerpo);
        if (nueva || e.Tiene("nombre")) campania.Nombre = e.Texto("nombre", requerido: true, max: 255) ?? campania.Nombre;
        short? Anio(string campo)
        {
            var valor = e.Entero(campo, requerido: true);
            if (valor is < 2000 or > 2100) { e.Error(campo, $"El campo {campo} debe estar entre 2000 y 2100."); return null; }
            return (short?)valor;
        }
        if (nueva || e.Tiene("anio_inicio")) campania.AnioInicio = Anio("anio_inicio") ?? campania.AnioInicio;
        if (nueva || e.Tiene("anio_fin")) campania.AnioFin = Anio("anio_fin") ?? campania.AnioFin;
        if (e.Tiene("activo")) campania.Activo = e.Booleano("activo") ?? campania.Activo;
        if (errores.Count == 0 && campania.AnioFin < campania.AnioInicio)
            e.Error("anio_fin", "El campo anio_fin debe ser mayor o igual que anio_inicio.");
        if (errores.Count > 0) return Invalido(errores);

        if (nueva) Db.Campanias.Add(campania);
        await Db.SaveChangesAsync(ct);
        var data = Catalogo.Campania(campania);
        return nueva
            ? StatusCode(StatusCodes.Status201Created, new { success = true, message = "Campaña creada exitosamente", data })
            : Ok(new { success = true, message = "Campaña actualizada exitosamente", data });
    }

    [HttpDelete("campanias/{id:long}")]
    [RequierePermiso("campanias.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var campania = await Db.Campanias.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (campania is null) return NoEncontrado("Campaña no encontrada");
        campania.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Campaña eliminada exitosamente" });
    }
}

/// <summary>Cargos. Como en Laravel, sus respuestas no van envueltas en { success, data }.</summary>
public class CargosController(AppDbContext db) : CatalogoControllerBase(db)
{
    [HttpGet("cargos")]
    public async Task<IActionResult> Lista(CancellationToken ct)
    {
        var q = Db.Cargos.AsNoTracking();
        if (Request.Query.TryGetValue("estado", out var estado))
        {
            var activo = estado.ToString() is "1" or "true";
            q = q.Where(c => c.Estado == (activo ? 1 : 0));
        }
        if (Request.Query.TryGetValue("empresa_id", out var empresa))
        {
            long? empresaId = long.TryParse(empresa.ToString(), out var n) ? n : null;
            q = q.Where(c => c.EmpresaId == empresaId);
        }
        var data = await q.OrderBy(c => c.Name).ThenBy(c => c.Id).ToListAsync(ct);
        return Ok(data.Select(Catalogo.Cargo));
    }

    [HttpGet("cargos/{id:long}")]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var c = await Db.Cargos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is null ? NotFound(new { message = "Cargo no encontrado" }) : Ok(Catalogo.Cargo(c));
    }

    [HttpPost("cargos")]
    [RequierePermiso("cargos.create")]
    public Task<IActionResult> Crear([FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(null, cuerpo, ct);

    [HttpPut("cargos/{id:long}")]
    [RequierePermiso("cargos.update")]
    public Task<IActionResult> Editar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct) => Guardar(id, cuerpo, ct);

    private async Task<IActionResult> Guardar(long? id, JsonElement cuerpo, CancellationToken ct)
    {
        var cargo = id is null ? new Cargo { Estado = 1 } : await Db.Cargos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (cargo is null) return NotFound(new { message = "Cargo no encontrado" });
        var nuevo = id is null;

        var (e, errores) = Leer(cuerpo);
        if (nuevo || e.Tiene("name")) cargo.Name = e.Texto("name", requerido: true, max: 100) ?? cargo.Name;
        if (e.Tiene("empresa_id"))
        {
            cargo.EmpresaId = e.Entero("empresa_id");
            await Existe(e, "empresa_id", cargo.EmpresaId, Db.Empresas, ct);
        }
        if (e.Tiene("tipo_de_puesto_id"))
        {
            cargo.TipoDePuestoId = e.Entero("tipo_de_puesto_id");
            await Existe(e, "tipo_de_puesto_id", cargo.TipoDePuestoId, Db.TiposDePuesto, ct);
        }
        if (e.Tiene("reporta_a"))
        {
            cargo.ReportaA = e.Entero("reporta_a");
            await Existe(e, "reporta_a", cargo.ReportaA, Db.Cargos, ct);
            if (id is not null && cargo.ReportaA == id) e.Error("reporta_a", "Un cargo no puede reportarse a sí mismo.");
        }
        if (e.Tiene("estado")) cargo.Estado = e.Booleano("estado") is false ? (byte)0 : (byte)1;
        if (errores.Count > 0)
            return UnprocessableEntity(new { message = "Error de validación", errors = Limpios(errores) });

        if (nuevo) Db.Cargos.Add(cargo);
        await Db.SaveChangesAsync(ct);
        var data = Catalogo.Cargo(cargo);
        return nuevo
            ? StatusCode(StatusCodes.Status201Created, new { message = "Cargo creado exitosamente", data })
            : Ok(new { message = "Cargo actualizado exitosamente", data });
    }

    [HttpDelete("cargos/{id:long}")]
    [RequierePermiso("cargos.delete")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var cargo = await Db.Cargos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (cargo is null) return NotFound(new { message = "Cargo no encontrado" });
        if (await Db.Personal.AnyAsync(p => p.CargoId == id, ct))
            return BadRequest(new { message = "No se puede eliminar el cargo porque tiene personal asignado" });
        cargo.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return Ok(new { message = "Cargo eliminado exitosamente" });
    }
}

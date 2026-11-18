using Insst.Api.Models;

namespace Insst.Api.Dtos;

// Forma del JSON de las pantallas de mantenimiento, igual a la de los modelos de Laravel
// (todas las columnas, con los casts de cada modelo). Empresa, sede y campaña reutilizan
// los DTO de la sincronización.

/// <summary>Área con su empresa: {id, name} en la lista, la empresa completa en el detalle.</summary>
public record AreaConEmpresa(long Id, long EmpresaId, string? IdareaNisira, string Name, string? CentroCosto, bool Activo,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, object? Empresa);

public record EmpresaConAreas(long Id, string Name, string? RazonSocial, string? Ruc, string? Domicilio,
    string? ActividadEconomica, string? IdempresaNisira, bool Activo,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, List<AreaSimple> Areas);

public record CargoSimple(long Id, string? Name, string? IdcargoNisira, DateOnly? FechacreacionNisira, long? EmpresaId,
    long? TipoDePuestoId, long? ReportaA, bool Estado, DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt);

public record AreaSimple(long Id, long EmpresaId, string? IdareaNisira, string Name, string? CentroCosto, bool Activo,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt);

/// <summary>
/// Personal con sus relaciones (scope conRelaciones de Laravel). Como en Laravel, la relación
/// reportaA se serializa como "reporta_a" y reemplaza al id del jefe; al crear o editar,
/// Laravel no la cargaba y "reporta_a" quedaba como id.
/// </summary>
public record PersonalConRelaciones(
    long Id, string? Dni, string? Name, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno,
    long? EmpresaId, long? AreaId, long? CargoId, long? TipoDeTrabajadorId, long? TipoDePersonalId,
    long? PlanillaId, object? ReportaA, string? CorreoEmpresa, string? CelularEmpresa, string? Genero,
    string? Sexo, DateOnly? FechaIngreso, DateOnly? FechaCese, bool Estado, bool Inspector,
    bool Seleccionado, bool Cesado, bool? Importado, DateTime? CreatedAt, DateTime? UpdatedAt,
    DateTime? DeletedAt, EmpresaDto? Empresa, AreaSimple? Area, CargoSimple? Cargo,
    object? TipoDeTrabajador, object? TipoDePersonal, object? Planilla);

public static class Catalogo
{
    public static EmpresaDto Empresa(Empresa e) => new(e.Id, e.Name, e.RazonSocial, e.Ruc, e.Domicilio,
        e.ActividadEconomica, e.IdempresaNisira, e.Activo, e.CreatedAt, e.UpdatedAt, e.DeletedAt);

    public static AreaConEmpresa Area(Area a, object? empresa) => new(a.Id, a.EmpresaId, a.IdareaNisira, a.Name,
        a.CentroCosto, a.Activo, a.CreatedAt, a.UpdatedAt, a.DeletedAt, empresa);

    public static AreaSimple AreaSimple(Area a) => new(a.Id, a.EmpresaId, a.IdareaNisira, a.Name, a.CentroCosto,
        a.Activo, a.CreatedAt, a.UpdatedAt, a.DeletedAt);

    public static FundoDto Fundo(Fundo f) => new(f.Id, f.Nombre, f.Ubicacion, f.Activo, f.CreatedAt, f.UpdatedAt, f.DeletedAt)
        { NumeroTrabajadores = f.NumeroTrabajadores };

    public static CampaniaDto Campania(Campania c) => new(c.Id, c.Nombre, c.AnioInicio, c.AnioFin, c.Activo,
        c.CreatedAt, c.UpdatedAt, c.DeletedAt);

    public static CargoSimple Cargo(Cargo c) => new(c.Id, c.Name, c.IdcargoNisira, c.FechacreacionNisira, c.EmpresaId,
        c.TipoDePuestoId, c.ReportaA, c.Estado != 0, c.CreatedAt, c.UpdatedAt, c.DeletedAt);

    /// <summary>Personal con las relaciones ya cargadas (Include) en la entidad.</summary>
    public static PersonalConRelaciones Personal(Personal p, bool conJefe) => new(
        p.Id, p.Dni, p.Name, p.Nombres, p.ApellidoPaterno, p.ApellidoMaterno, p.EmpresaId, p.AreaId,
        p.CargoId, p.TipoDeTrabajadorId, p.TipoDePersonalId, p.PlanillaId,
        conJefe ? (p.Jefe is null ? null : PersonalDto.Desde(p.Jefe)) : p.ReportaA,
        p.CorreoEmpresa, p.CelularEmpresa, p.Genero, p.Sexo, p.FechaIngreso, p.FechaCese, p.Estado != 0,
        p.Inspector, p.Seleccionado != 0, p.Cesado != 0, p.Importado is null ? null : p.Importado != 0,
        p.CreatedAt, p.UpdatedAt, p.DeletedAt,
        p.Empresa is null ? null : Empresa(p.Empresa),
        p.Area is null ? null : AreaSimple(p.Area),
        p.Cargo is null ? null : Cargo(p.Cargo),
        p.TipoDeTrabajador is { } tt ? new TipoDeTrabajadorSimple(tt.Id, tt.IdtipotrabajadorNisira, tt.Name, tt.EmpresaId,
            tt.Estado != 0, tt.CreatedAt, tt.UpdatedAt, tt.DeletedAt) : null,
        p.TipoDePersonal is { } tp ? new TipoDePersonalSimple(tp.Id, tp.IdtipopersonalNisira, tp.Name, tp.EmpresaId,
            tp.Estado != 0, tp.CreatedAt, tp.UpdatedAt, tp.DeletedAt) : null,
        p.Planilla is { } pl ? new PlanillaSimple(pl.Id, pl.Name, pl.IdplanillaNisira, pl.EmpresaId,
            pl.Estado != 0, pl.CreatedAt, pl.UpdatedAt, pl.DeletedAt) : null);
}

public record TipoDeTrabajadorSimple(long Id, string? IdtipotrabajadorNisira, string? Name, long? EmpresaId, bool Estado,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt);

public record TipoDePersonalSimple(long Id, string? IdtipopersonalNisira, string? Name, long? EmpresaId, bool Estado,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt);

public record PlanillaSimple(long Id, string? Name, string? IdplanillaNisira, long? EmpresaId, bool Estado,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt);

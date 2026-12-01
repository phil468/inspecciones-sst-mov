using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Insst.Api.Models;

[Table("empresas")]
public class Empresa : EntidadBase
{
    [MaxLength(100)] public string Name { get; set; } = string.Empty;
    [MaxLength(255)] public string? RazonSocial { get; set; }
    [MaxLength(20)] public string? Ruc { get; set; }
    [MaxLength(255)] public string? Domicilio { get; set; }
    [MaxLength(255)] public string? ActividadEconomica { get; set; }
    [MaxLength(10)] public string? IdempresaNisira { get; set; }
    public bool Activo { get; set; } = true;
}

[Table("areas")]
public class Area : EntidadBase
{
    public long EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    [MaxLength(50)] public string? IdareaNisira { get; set; }
    [MaxLength(250)] public string Name { get; set; } = string.Empty;
    [MaxLength(250)] public string? CentroCosto { get; set; }
    public bool Activo { get; set; } = true;
}

/// <summary>Sede (en la interfaz se llama "sede"; en la base, fundo).</summary>
[Table("fundos")]
public class Fundo : EntidadBase
{
    [MaxLength(255)] public string Nombre { get; set; } = string.Empty;
    [MaxLength(255)] public string? Ubicacion { get; set; }
    /// <summary>N° de trabajadores en el centro laboral (sale en el formato de inspección).</summary>
    public int? NumeroTrabajadores { get; set; }
    public bool Activo { get; set; } = true;
}

[Table("campanias")]
public class Campania : EntidadBase
{
    [MaxLength(255)] public string Nombre { get; set; } = string.Empty;
    public short AnioInicio { get; set; }
    public short AnioFin { get; set; }
    public bool Activo { get; set; } = true;
}

[Table("nivel_jerarquicos")]
public class NivelJerarquico : EntidadBase
{
    [MaxLength(100)] public string Name { get; set; } = string.Empty;
    public byte Estado { get; set; } = 1;
}

/// <summary>En el esquema original nivel_jerarquico_id no tiene clave foránea; se conserva así.</summary>
[Table("tipo_de_puestos")]
public class TipoDePuesto : EntidadBase
{
    [MaxLength(100)] public string Name { get; set; } = string.Empty;
    public long? NivelJerarquicoId { get; set; }
    public byte Estado { get; set; } = 1;
}

/// <summary>En el esquema original tipo_de_puesto_id no tiene clave foránea; se conserva así.</summary>
[Table("cargos")]
public class Cargo : EntidadBase
{
    [MaxLength(100)] public string? Name { get; set; }
    [MaxLength(50)] public string? IdcargoNisira { get; set; }
    public DateOnly? FechacreacionNisira { get; set; }
    public long? EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public long? TipoDePuestoId { get; set; }
    public long? ReportaA { get; set; }
    public Cargo? CargoSuperior { get; set; }
    public byte Estado { get; set; } = 1;
}

[Table("tipo_de_trabajador")]
public class TipoDeTrabajador : EntidadBase
{
    [MaxLength(50)] public string? IdtipotrabajadorNisira { get; set; }
    [MaxLength(100)] public string? Name { get; set; }
    public long? EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public byte Estado { get; set; } = 1;
}

[Table("tipo_de_personal")]
public class TipoDePersonal : EntidadBase
{
    [MaxLength(50)] public string? IdtipopersonalNisira { get; set; }
    [MaxLength(100)] public string? Name { get; set; }
    public long? EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public byte Estado { get; set; } = 1;
}

[Table("planillas")]
public class Planilla : EntidadBase
{
    [MaxLength(100)] public string? Name { get; set; }
    [MaxLength(50)] public string? IdplanillaNisira { get; set; }
    public long? EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public byte Estado { get; set; } = 1;
}

[Table("personal")]
public class Personal : EntidadBase
{
    [MaxLength(100)] public string? Dni { get; set; }
    [MaxLength(250)] public string? Name { get; set; }
    [MaxLength(250)] public string? Nombres { get; set; }
    [MaxLength(250)] public string? ApellidoPaterno { get; set; }
    [MaxLength(250)] public string? ApellidoMaterno { get; set; }
    public long? EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public long? AreaId { get; set; }
    public Area? Area { get; set; }
    public long? CargoId { get; set; }
    public Cargo? Cargo { get; set; }
    public long? TipoDeTrabajadorId { get; set; }
    public TipoDeTrabajador? TipoDeTrabajador { get; set; }
    public long? TipoDePersonalId { get; set; }
    public TipoDePersonal? TipoDePersonal { get; set; }
    public long? PlanillaId { get; set; }
    public Planilla? Planilla { get; set; }
    public long? ReportaA { get; set; }
    public Personal? Jefe { get; set; }
    [MaxLength(250)] public string? CorreoEmpresa { get; set; }
    [MaxLength(250)] public string? CelularEmpresa { get; set; }
    [MaxLength(1)] public string? Genero { get; set; }
    [MaxLength(1)] public string? Sexo { get; set; }
    public DateOnly? FechaIngreso { get; set; }
    public DateOnly? FechaCese { get; set; }
    public byte Estado { get; set; } = 1;
    /// <summary>Indica si el personal puede ser inspector.</summary>
    public bool Inspector { get; set; }
    /// <summary>Quién decidió la marca de inspector: "auto" (por área del directorio), "excluido" (un administrador la quitó) o null (a mano).</summary>
    [MaxLength(20)] public string? InspectorOrigen { get; set; }
    /// <summary>Último área de la persona en el directorio (.31): sirve para saber si salió de un área inspectora.</summary>
    [MaxLength(250)] public string? AreaDirectorio { get; set; }
    /// <summary>Indica si fue seleccionado para la campaña actual.</summary>
    public byte Seleccionado { get; set; }
    public byte Cesado { get; set; }
    public byte? Importado { get; set; }
}

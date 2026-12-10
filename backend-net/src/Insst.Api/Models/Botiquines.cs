using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Insst.Api.Models;

/// <summary>Valores permitidos del módulo de botiquines (formato SIG-FR-055).</summary>
public static class ValoresBotiquin
{
    public const string Fijo = "fijo";
    public const string Portatil = "portatil";
    public static readonly string[] Tipos = [Fijo, Portatil];

    public const string UsoPendiente = "pendiente";
    public const string UsoValidado = "validado";
    public const string UsoRechazado = "rechazado";
    public static readonly string[] EstadosUso = [UsoPendiente, UsoValidado, UsoRechazado];
}

/// <summary>
/// Insumo que debe tener un tipo de botiquín, con la cantidad mínima del estándar SCJ-EST-77.
/// Cada tipo (fijo o portátil) tiene su propia lista; se edita en Mantenimiento.
/// </summary>
[Table("botiquin_insumos")]
public class BotiquinInsumo : EntidadBase
{
    [MaxLength(10)] public string Tipo { get; set; } = ValoresBotiquin.Fijo;
    [MaxLength(150)] public string Nombre { get; set; } = string.Empty;
    /// <summary>Cantidad mínima, en la unidad indicada.</summary>
    public int Minimo { get; set; }
    /// <summary>Unidad de la cantidad: «und.», «pqts.», «par»…</summary>
    [MaxLength(20)] public string Unidad { get; set; } = "und.";
    /// <summary>Presentación que sale en el Excel debajo del mínimo: «70°, 500 ml», «10 cm x 10 cm»…</summary>
    [MaxLength(100)] public string? Presentacion { get; set; }
    /// <summary>Si se anota fecha de vencimiento (la tijera o la pinza no vencen).</summary>
    public bool ControlaVencimiento { get; set; } = true;
    /// <summary>Orden de la columna en el formato.</summary>
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
}

/// <summary>
/// Botiquín inspeccionado cada mes. Fijo: está en una sede y ubicación. Portátil: va en un vehículo.
/// El código va impreso en su QR (sst.movitecnica.pe/botiquin/&lt;código&gt;).
/// </summary>
[Table("botiquines")]
public class Botiquin : EntidadBase
{
    [MaxLength(30)] public string Codigo { get; set; } = string.Empty;
    [MaxLength(10)] public string Tipo { get; set; } = ValoresBotiquin.Fijo;
    public long? FundoId { get; set; }
    public Fundo? Fundo { get; set; }
    public long? AreaId { get; set; }
    public Area? Area { get; set; }
    /// <summary>Lugar dentro de la sede (fijo): «Garita», «Almacén central»…</summary>
    [MaxLength(150)] public string? Ubicacion { get; set; }
    [MaxLength(20)] public string? Placa { get; set; }
    [MaxLength(60)] public string? Marca { get; set; }
    [MaxLength(60)] public string? TipoVehiculo { get; set; }
    [MaxLength(500)] public string? Observaciones { get; set; }
    public bool Activo { get; set; } = true;
}

/// <summary>
/// Inspección mensual de un botiquín: una por botiquín y mes. Se cierra al registrarse.
/// Es no conforme si un insumo no llega al mínimo o está vencido; el sistema lo calcula.
/// </summary>
[Table("botiquin_inspecciones")]
public class BotiquinInspeccion : EntidadOffline
{
    public long BotiquinId { get; set; }
    public Botiquin? Botiquin { get; set; }
    public short Anio { get; set; }
    public byte Mes { get; set; }
    /// <summary>Momento de la inspección (UTC).</summary>
    public DateTime FechaInspeccion { get; set; }
    /// <summary>Usuario que inició sesión y la registró.</summary>
    public long UserId { get; set; }
    public User? User { get; set; }
    /// <summary>Persona que inspeccionó («Inspeccionado por» del formato).</summary>
    public long? PersonalId { get; set; }
    public Personal? Personal { get; set; }
    /// <summary>Nombre de quien inspeccionó en ese momento (por si la ficha cambia después).</summary>
    [MaxLength(250)] public string? InspeccionadoPor { get; set; }
    public bool Conforme { get; set; }
    [MaxLength(1000)] public string? Observaciones { get; set; }
    /// <summary>Ruta relativa de la foto del botiquín.</summary>
    [MaxLength(500)] public string? Foto { get; set; }
    [Column(TypeName = "decimal(9,6)")] public decimal? Latitud { get; set; }
    [Column(TypeName = "decimal(9,6)")] public decimal? Longitud { get; set; }
    /// <summary>Firma de quien inspeccionó, en base64 (data URL), como en las demás inspecciones.</summary>
    public string? Firma { get; set; }
    /// <summary>Revisión de la inspección (portátiles): solo deja constancia, no cambia el resultado.</summary>
    public long? RevisadoPorUserId { get; set; }
    public DateTime? RevisadoAt { get; set; }
    [MaxLength(500)] public string? RevisionComentario { get; set; }
    /// <summary>Si ya se envió el aviso de vencimiento próximo de esta inspección.</summary>
    public DateTime? AvisoVencimientoAt { get; set; }

    public List<BotiquinInspeccionItem> Items { get; set; } = [];
}

/// <summary>
/// Conteo de un insumo en una inspección. Guarda una copia del nombre y del mínimo para que el
/// historial y el Excel no cambien si después se edita el catálogo.
/// </summary>
[Table("botiquin_inspeccion_items")]
public class BotiquinInspeccionItem
{
    public long Id { get; set; }
    public long InspeccionId { get; set; }
    public BotiquinInspeccion? Inspeccion { get; set; }
    public long? InsumoId { get; set; }
    public BotiquinInsumo? Insumo { get; set; }
    [MaxLength(150)] public string NombreInsumo { get; set; } = string.Empty;
    [MaxLength(100)] public string? Presentacion { get; set; }
    [MaxLength(20)] public string Unidad { get; set; } = "und.";
    public int Minimo { get; set; }
    public int Orden { get; set; }
    public int Cantidad { get; set; }
    /// <summary>Vencimiento más próximo si hay varias unidades; null si el insumo no vence o falta.</summary>
    public DateOnly? FechaVencimiento { get; set; }
    public bool Cumple { get; set; }
    public bool Vencido { get; set; }
}

/// <summary>
/// Uso de insumos registrado desde el QR del botiquín, sin iniciar sesión. Quien lo registra se
/// identifica con su DNI (debe estar en Personal) y la inspectora lo valida o lo rechaza.
/// </summary>
[Table("botiquin_usos")]
public class BotiquinUso : EntidadBase
{
    public long BotiquinId { get; set; }
    public Botiquin? Botiquin { get; set; }
    public long PersonalId { get; set; }
    public Personal? Personal { get; set; }
    [MaxLength(1000)] public string Descripcion { get; set; } = string.Empty;
    [MaxLength(12)] public string Estado { get; set; } = ValoresBotiquin.UsoPendiente;
    public long? ValidadoPorUserId { get; set; }
    public DateTime? ValidadoAt { get; set; }
    [MaxLength(500)] public string? MotivoRechazo { get; set; }
    /// <summary>IP de origen, para el límite de envíos.</summary>
    [MaxLength(64)] public string? Ip { get; set; }

    public List<BotiquinUsoItem> Items { get; set; } = [];
}

/// <summary>
/// Persona habilitada por un tiempo (como máximo hasta fin de mes) para inspeccionar un botiquín,
/// o todos si BotiquinId es null, sin cambiar su rol.
/// </summary>
[Table("botiquin_habilitaciones")]
public class BotiquinHabilitacion : IAuditable
{
    public long Id { get; set; }
    public long PersonalId { get; set; }
    public Personal? Personal { get; set; }
    public long? BotiquinId { get; set; }
    public Botiquin? Botiquin { get; set; }
    public DateOnly Desde { get; set; }
    /// <summary>Último día en que puede inspeccionar (inclusive, día de Lima).</summary>
    public DateOnly Hasta { get; set; }
    public long HabilitadoPorUserId { get; set; }
    public DateTime? RevocadaAt { get; set; }
    public long? RevocadaPorUserId { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>Insumo y cantidad usados en un registro de uso.</summary>
[Table("botiquin_uso_items")]
public class BotiquinUsoItem
{
    public long Id { get; set; }
    public long UsoId { get; set; }
    public BotiquinUso? Uso { get; set; }
    public long? InsumoId { get; set; }
    public BotiquinInsumo? Insumo { get; set; }
    [MaxLength(150)] public string NombreInsumo { get; set; } = string.Empty;
    public int Cantidad { get; set; }
}

using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Insst.Api.Models;

/// <summary>Valores permitidos en las columnas que en MariaDB eran ENUM.</summary>
public static class Valores
{
    public static readonly string[] TiposInspeccion = ["Planeada", "No Planeada", "Gerencia", "Comité SST", "Otro"];
    public static readonly string[] NivelesRiesgo = ["Alto", "Medio", "Bajo"];
    public const string Abierto = "Abierto";
    public const string Cerrado = "Cerrado";
    /// <summary>
    /// Estados guardados. "Vencido" no se guarda: es un hallazgo Abierto cuya fecha límite ya pasó
    /// (ver <see cref="Services.EstadosHallazgo"/>).
    /// </summary>
    public static readonly string[] EstadosResultado = [Abierto, Cerrado];
    public static readonly string[] EstadosFoto = ["pendiente", "aprobada", "rechazada"];
}

/// <summary>
/// fundo_id no tiene clave foránea en el esquema original; se conserva así.
/// Version es el contador que usa la sincronización para detectar conflictos.
/// </summary>
[Table("inspecciones")]
public class Inspeccion : EntidadOffline
{
    public long UserId { get; set; }
    public User? User { get; set; }
    public long EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public long? AreaId { get; set; }
    public Area? Area { get; set; }
    public long? FundoId { get; set; }
    /// <summary>Sede escrita a mano cuando no está en el catálogo (opción «Otro»); entonces FundoId es null.</summary>
    [MaxLength(250)] public string? SedeOtro { get; set; }
    [MaxLength(20)] public string TipoInspeccion { get; set; } = "Planeada";
    [MaxLength(250)] public string? TipoInspeccionOtro { get; set; }
    public DateTime? VigenciaDesde { get; set; }
    public DateTime? VigenciaHasta { get; set; }
    [MaxLength(250)] public string? RazonSocial { get; set; }
    [MaxLength(11)] public string? Ruc { get; set; }
    public string? Domicilio { get; set; }
    [MaxLength(250)] public string? ActividadEconomica { get; set; }
    public string? ZonaInspeccionada { get; set; }
    /// <summary>Ya no se pide (noviembre de 2026); se conserva el de las inspecciones anteriores.</summary>
    [MaxLength(100)] public string NumeroRegistro { get; set; } = string.Empty;
    public DateTime? FechaHoraInspeccion { get; set; }
    public string? Comentario { get; set; }
    public string? Objetivo { get; set; }
    public string? DescripcionCausa { get; set; }
    public string? ConclusionesRecomendaciones { get; set; }
    public bool Synced { get; set; }
    public DateTime? SyncedAt { get; set; }
    public DateTime? ServerUpdatedAt { get; set; }
    public long Version { get; set; } = 1;

    public List<InspeccionArea> Areas { get; set; } = [];
    public List<InspeccionInspector> Inspectores { get; set; } = [];
    public List<InspeccionResponsableArea> ResponsablesArea { get; set; } = [];
    public ResponsableRegistro? ResponsableRegistro { get; set; }
    public List<ResultadoInspeccion> Resultados { get; set; } = [];
}

[Table("inspeccion_areas")]
public class InspeccionArea : EntidadOffline
{
    public long InspeccionId { get; set; }
    public Inspeccion? Inspeccion { get; set; }
    public long AreaId { get; set; }
    public Area? Area { get; set; }
}

[Table("inspeccion_inspectores")]
public class InspeccionInspector : EntidadOffline
{
    public long InspeccionId { get; set; }
    public Inspeccion? Inspeccion { get; set; }
    public long PersonalId { get; set; }
    public Personal? Personal { get; set; }
    public DateOnly? FechaFirma { get; set; }
    public string? FirmaDigital { get; set; }
}

[Table("inspeccion_responsables_area")]
public class InspeccionResponsableArea : EntidadOffline
{
    public long InspeccionId { get; set; }
    public Inspeccion? Inspeccion { get; set; }
    public long AreaId { get; set; }
    public Area? Area { get; set; }
    public long PersonalId { get; set; }
    public Personal? Personal { get; set; }
}

/// <summary>Responsable del registro (quien firma). Hay como máximo uno por inspección.</summary>
[Table("responsable_registro")]
public class ResponsableRegistro : EntidadOffline
{
    public long InspeccionId { get; set; }
    public Inspeccion? Inspeccion { get; set; }
    public long PersonalId { get; set; }
    public Personal? Personal { get; set; }
    public DateOnly? FechaFirma { get; set; }
    /// <summary>Imagen de la firma en base64 (data URL), como la de los inspectores.</summary>
    public string? FirmaDigital { get; set; }
}

/// <summary>Hallazgo, acto o condición encontrado en una inspección.</summary>
[Table("resultados_inspeccion")]
public class ResultadoInspeccion : EntidadOffline
{
    public long InspeccionId { get; set; }
    public Inspeccion? Inspeccion { get; set; }
    public long? ResponsableId { get; set; }
    public Personal? Responsable { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public string? RegistroFotograficoInicial { get; set; }
    [MaxLength(20)] public string? FotoInicialEstado { get; set; }
    public string? FotoInicialComentario { get; set; }
    public long? FotoInicialAprobadorId { get; set; }
    public Personal? FotoInicialAprobador { get; set; }
    public DateTime? FotoInicialAprobadaAt { get; set; }
    [MaxLength(10)] public string NivelRiesgo { get; set; } = string.Empty;
    public string? AccionTomar { get; set; }
    /// <summary>Área donde se encontró el hallazgo (formato SIG-FR-056). Null en los anteriores: se usa el área de la inspección.</summary>
    public long? AreaId { get; set; }
    public Area? Area { get; set; }
    /// <summary>Comentarios del hallazgo (columna COMENTARIOS del formato).</summary>
    public string? Comentarios { get; set; }
    [MaxLength(20)] public string Estado { get; set; } = Valores.Abierto;
    /// <summary>Plazo para levantar el hallazgo; lo escribe el inspector ("FECHA PROGRAMADA" del formato).</summary>
    public DateOnly? FechaLimite { get; set; }
    /// <summary>Día en que el hallazgo quedó Cerrado (hora de Lima). Lo pone el servidor.</summary>
    public DateOnly? FechaCierre { get; set; }
    public string? RegistroFotograficoFinal { get; set; }
    [MaxLength(20)] public string? FotoFinalEstado { get; set; }
    public string? FotoFinalComentario { get; set; }
    public long? FotoFinalAprobadorId { get; set; }
    public Personal? FotoFinalAprobador { get; set; }
    public DateTime? FotoFinalAprobadaAt { get; set; }
    public bool Synced { get; set; }
    public DateTime? SyncedAt { get; set; }

    public List<ResultadoResponsable> Responsables { get; set; } = [];
    public List<ResultadoResponsableLevantamiento> ResponsablesLevantamiento { get; set; } = [];
    public List<ResultadoVisor> Visores { get; set; } = [];
}

[Table("resultado_responsables")]
public class ResultadoResponsable : EntidadOffline
{
    public long ResultadoId { get; set; }
    public ResultadoInspeccion? Resultado { get; set; }
    public long PersonalId { get; set; }
    public Personal? Personal { get; set; }
}

[Table("resultado_responsables_levantamiento")]
public class ResultadoResponsableLevantamiento : EntidadOffline
{
    public long ResultadoId { get; set; }
    public ResultadoInspeccion? Resultado { get; set; }
    public long PersonalId { get; set; }
    public Personal? Personal { get; set; }
}

[Table("resultado_visores")]
public class ResultadoVisor : EntidadOffline
{
    public long ResultadoId { get; set; }
    public ResultadoInspeccion? Resultado { get; set; }
    public long PersonalId { get; set; }
    public Personal? Personal { get; set; }
}

[Table("notification_logs")]
public class NotificationLog : IAuditable
{
    public long Id { get; set; }
    public long? InspeccionId { get; set; }
    public long? PersonalId { get; set; }
    [MaxLength(255)] public string Canal { get; set; } = string.Empty;
    [MaxLength(255)] public string Estado { get; set; } = string.Empty;
    public string? Motivo { get; set; }
    /// <summary>JSON con el detalle del envío.</summary>
    public string? Detalles { get; set; }
    public int? ResultadosCount { get; set; }

    /// <summary>
    /// Cola de correos (nuevo, no existe en MariaDB): intentos hechos y cuándo toca el siguiente.
    /// Los registros copiados de Laravel quedan con null y nunca se reenvían.
    /// </summary>
    public int Intentos { get; set; }
    public DateTime? ProximoIntentoAt { get; set; }
    // Datos del destinatario al momento de avisar (se conservan aunque luego cambien).
    [MaxLength(255)] public string? Destinatario { get; set; }
    [MaxLength(255)] public string? Correo { get; set; }
    [MaxLength(255)] public string? Cargo { get; set; }
    /// <summary>Su rol en la inspección (responsable, inspector...).</summary>
    [MaxLength(100)] public string? Rol { get; set; }
    public long? EnviadoPorUserId { get; set; }
    [MaxLength(255)] public string? EnviadoPor { get; set; }
    public DateTime? EnviadoAt { get; set; }

    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>Módulo heredado de la plantilla inicial (registros de campaña). Se migra para no perder datos.</summary>
[Table("registros")]
public class Registro : EntidadBase
{
    [MaxLength(36)] public string? LocalId { get; set; }
    public long UserId { get; set; }
    public User? User { get; set; }
    public long CampaniaId { get; set; }
    public Campania? Campania { get; set; }
    public long FundoId { get; set; }
    public Fundo? Fundo { get; set; }
    [Column(TypeName = "decimal(10,2)")] public decimal Cantidad { get; set; }
    [MaxLength(255)] public string? NumeroTractor { get; set; }
    public string? Observaciones { get; set; }
    public DateTime FechaRegistro { get; set; }
    public bool Synced { get; set; }
    public DateTime? SyncedAt { get; set; }
}

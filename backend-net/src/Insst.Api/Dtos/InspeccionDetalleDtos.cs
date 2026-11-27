using System.Text.Json.Serialization;


namespace Insst.Api.Dtos;

// JSON de GET /inspecciones/{id}, igual al scope conRelaciones() de Laravel. Se diferencia del
// de la sincronización en que cada persona incluye cargo_id y en que añade responsables_area,
// resultados[].responsables y responsable_registro.

public record PersonaConCargo(long Id, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno, long? CargoId);

public record InspectorDetalle(
    long Id, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno, long? CargoId, PivotInspector Pivot);

public record PersonaDeResultadoDetalle(
    long Id, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno, long? CargoId, PivotResultadoPersona Pivot);

public record AreaNombre(long Id, string Name);

public record ResponsableAreaDto(
    long Id, string LocalId, long InspeccionId, long AreaId, long PersonalId, DateTime? CreatedAt, DateTime? UpdatedAt,
    DateTime? DeletedAt, PersonaMini? Personal, AreaNombre? Area);

public record ResultadoResponsableDto(
    long Id, string LocalId, long ResultadoId, long PersonalId, DateTime? CreatedAt, DateTime? UpdatedAt,
    DateTime? DeletedAt, PersonaMini? Personal);

public record ResultadoDetalleDto(
    long Id, string LocalId, long InspeccionId, long? ResponsableId, string Descripcion,
    string? RegistroFotograficoInicial, string? FotoInicialEstado, string? FotoInicialComentario,
    long? FotoInicialAprobadorId, DateTime? FotoInicialAprobadaAt, string NivelRiesgo, string? AccionTomar,
    string Estado, DateOnly? FechaCierre, string? RegistroFotograficoFinal, string? FotoFinalEstado,
    string? FotoFinalComentario, long? FotoFinalAprobadorId, DateTime? FotoFinalAprobadaAt, bool Synced,
    DateTime? SyncedAt, DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt,
    List<ResultadoResponsableDto> Responsables, PersonaConCargo? Responsable,
    List<PersonaDeResultadoDetalle> Visores, List<PersonaDeResultadoDetalle> ResponsablesLevantamiento,
    PersonaConCargo? FotoFinalAprobador, PersonaConCargo? FotoInicialAprobador)
{
    public DateOnly? FechaLimite { get; init; }
    public long? AreaId { get; init; }
    public AreaNombre? Area { get; init; }
    public string? Comentarios { get; init; }
}

public record ResponsableRegistroDetalleDto(
    long Id, string LocalId, long InspeccionId, long PersonalId, DateOnly? FechaFirma, string? FirmaDigital,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, PersonaConCargo? Personal);

public record InspeccionDetalleDto(
    long Id, string LocalId, long UserId, long EmpresaId, long? AreaId, long? FundoId, string TipoInspeccion,
    string? TipoInspeccionOtro, DateTime? VigenciaDesde, DateTime? VigenciaHasta, string? RazonSocial,
    string? Ruc, string? Domicilio, string? ActividadEconomica, string? ZonaInspeccionada, string NumeroRegistro,
    DateTime? FechaHoraInspeccion, string? Comentario, string? Objetivo, string? DescripcionCausa,
    string? ConclusionesRecomendaciones, bool Synced, DateTime? SyncedAt, DateTime? CreatedAt,
    DateTime? UpdatedAt, DateTime? DeletedAt, long Version,
    UserMini? User, EmpresaMini? Empresa, FundoMini? Fundo, AreaMini? Area, List<AreaDeInspeccion> Areas,
    List<InspectorDetalle> Inspectores, List<ResponsableAreaDto> ResponsablesArea,
    List<ResultadoDetalleDto> Resultados, ResponsableRegistroDetalleDto? ResponsableRegistro)
{
    public string? SedeOtro { get; init; }
}

/// <summary>Hallazgo devuelto tras aprobar o rechazar una foto. El aprobador va sin datos personales.</summary>
public record ResultadoAprobacionDto(
    long Id, string LocalId, long InspeccionId, long? ResponsableId, string Descripcion,
    string? RegistroFotograficoInicial, string? FotoInicialEstado, string? FotoInicialComentario,
    long? FotoInicialAprobadorId, DateTime? FotoInicialAprobadaAt, string NivelRiesgo, string? AccionTomar,
    string Estado, DateOnly? FechaCierre, string? RegistroFotograficoFinal, string? FotoFinalEstado,
    string? FotoFinalComentario, long? FotoFinalAprobadorId, DateTime? FotoFinalAprobadaAt, bool Synced,
    DateTime? SyncedAt, DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt)
{
    public DateOnly? FechaLimite { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PersonaMini? FotoInicialAprobador { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PersonaMini? FotoFinalAprobador { get; init; }
}

public record AprobacionRequest(string? Accion, string? Comentario);
public record FotoFinalRequest(string? Foto);

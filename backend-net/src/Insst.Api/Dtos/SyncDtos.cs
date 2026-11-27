using System.Text.Json.Serialization;
using Insst.Api.Serialization;

namespace Insst.Api.Dtos;

// Forma del JSON de descarga, igual a la que devolvía Laravel. El serializador pasa los
// nombres a snake_case. Los campos "pivot" reproducen los datos de las tablas intermedias.

public record PersonaMini(long Id, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno);

public record UserMini(long Id, string Name, string Email);
public record EmpresaMini(long Id, string Name, string? RazonSocial, string? Ruc);
public record AreaMini(long Id, string Name, long EmpresaId);
public record FundoMini(long Id, string Nombre);
public record IdNombre(long Id, string? Name);

public record PivotArea(long InspeccionId, long AreaId, DateTime? CreatedAt, DateTime? UpdatedAt);
public record AreaDeInspeccion(long Id, string Name, PivotArea Pivot);

/// <summary>fecha_firma sale como texto "AAAA-MM-DD": en Laravel el pivot no la convertía.</summary>
public record PivotInspector(
    long InspeccionId, long PersonalId, string LocalId,
    [property: JsonConverter(typeof(FechaSimpleConverter))] DateOnly? FechaFirma, string? FirmaDigital,
    DateTime? CreatedAt, DateTime? UpdatedAt);
public record InspectorDeInspeccion(
    long Id, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno, PivotInspector Pivot);

public record PivotResultadoPersona(long ResultadoId, long PersonalId, DateTime? CreatedAt, DateTime? UpdatedAt, string LocalId);
public record PersonaDeResultado(
    long Id, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno, PivotResultadoPersona Pivot);

public record ResultadoDto(
    long Id, string LocalId, long InspeccionId, long? ResponsableId, string Descripcion,
    string? RegistroFotograficoInicial, string? FotoInicialEstado, string? FotoInicialComentario,
    long? FotoInicialAprobadorId, DateTime? FotoInicialAprobadaAt, string NivelRiesgo, string? AccionTomar,
    string Estado, DateOnly? FechaCierre, string? RegistroFotograficoFinal, string? FotoFinalEstado,
    string? FotoFinalComentario, long? FotoFinalAprobadorId, DateTime? FotoFinalAprobadaAt, bool Synced,
    DateTime? SyncedAt, DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt,
    List<PersonaDeResultado> Visores, List<PersonaDeResultado> ResponsablesLevantamiento,
    PersonaMini? Responsable, PersonaMini? FotoFinalAprobador, PersonaMini? FotoInicialAprobador)
{
    public DateOnly? FechaLimite { get; init; }
    public long? AreaId { get; init; }
    public string? Comentarios { get; init; }
}

public record ResponsableRegistroDto(
    long Id, string LocalId, long InspeccionId, long PersonalId, DateOnly? FechaFirma, string? FirmaDigital,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, PersonaMini? Personal);

/// <summary>Todas las columnas de la inspección salvo server_updated_at, que Laravel ocultaba.</summary>
public record InspeccionDto(
    long Id, string LocalId, long UserId, long EmpresaId, long? AreaId, long? FundoId, string TipoInspeccion,
    string? TipoInspeccionOtro, DateTime? VigenciaDesde, DateTime? VigenciaHasta, string? RazonSocial,
    string? Ruc, string? Domicilio, string? ActividadEconomica, string? ZonaInspeccionada, string NumeroRegistro,
    DateTime? FechaHoraInspeccion, string? Comentario, string? Objetivo, string? DescripcionCausa,
    string? ConclusionesRecomendaciones, bool Synced, DateTime? SyncedAt, DateTime? CreatedAt,
    DateTime? UpdatedAt, DateTime? DeletedAt, long Version,
    UserMini? User, EmpresaMini? Empresa, AreaMini? Area, List<AreaDeInspeccion> Areas, FundoMini? Fundo,
    List<InspectorDeInspeccion> Inspectores, List<ResultadoDto> Resultados,
    ResponsableRegistroDto? ResponsableRegistro)
{
    /// <summary>Sede escrita a mano (opción «Otro»).</summary>
    public string? SedeOtro { get; init; }
}

public record Tombstone(string LocalId, DateTime? DeletedAt);

public record Paginacion(int Total, int PerPage, int CurrentPage, int LastPage);

// ---- Catálogos

public record CampaniaDto(long Id, string Nombre, int AnioInicio, int AnioFin, bool Activo,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt);

public record FundoDto(long Id, string Nombre, string? Ubicacion, bool Activo,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt)
{
    public int? NumeroTrabajadores { get; init; }
}

public record EmpresaDto(long Id, string Name, string? RazonSocial, string? Ruc, string? Domicilio,
    string? ActividadEconomica, string? IdempresaNisira, bool Activo,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt);

public record AreaDto(long Id, long EmpresaId, string? IdareaNisira, string Name, string? CentroCosto, bool Activo,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, IdNombre? Empresa);

public record CargoDto(long Id, string? Name, string? IdcargoNisira, DateOnly? FechacreacionNisira, long? EmpresaId,
    long? TipoDePuestoId, long? ReportaA, bool Estado, DateTime? CreatedAt, DateTime? UpdatedAt,
    DateTime? DeletedAt, IdNombre? Empresa);

public record TipoDeTrabajadorDto(long Id, string? IdtipotrabajadorNisira, string? Name, long? EmpresaId, bool Estado,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, IdNombre? Empresa);

public record TipoDePersonalDto(long Id, string? IdtipopersonalNisira, string? Name, long? EmpresaId, bool Estado,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, IdNombre? Empresa);

public record PlanillaDto(long Id, string? Name, string? IdplanillaNisira, long? EmpresaId, bool Estado,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, IdNombre? Empresa);

public record PersonalCatalogoDto(long Id, string? Dni, string? Nombres, string? ApellidoPaterno,
    string? ApellidoMaterno, long? EmpresaId, long? AreaId, long? CargoId, bool Inspector, bool Cesado,
    string? CorreoEmpresa, string? Name);

// ---- Registros (módulo heredado)

public record CampaniaMini(long Id, string Nombre);

/// <summary>cantidad sale como texto con dos decimales ("12.50"), como el cast decimal:2 de Laravel.</summary>
public record RegistroDto(long Id, string? LocalId, long UserId, long CampaniaId, long FundoId,
    [property: JsonConverter(typeof(DecimalTextoConverter))] decimal Cantidad,
    string? NumeroTractor, string? Observaciones, DateTime FechaRegistro, bool Synced, DateTime? SyncedAt,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, UserMini? User, CampaniaMini? Campania,
    FundoMini? Fundo);

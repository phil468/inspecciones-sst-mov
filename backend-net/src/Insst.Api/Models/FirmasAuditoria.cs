using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Insst.Api.Models;

/// <summary>
/// Firma que una persona guarda para reutilizarla al firmar inspecciones. Solo se guarda con su
/// consentimiento expreso (Ley 29733): se registra cuándo, desde dónde y qué texto aceptó. Al
/// borrarla se elimina la imagen y la fila. Las firmas ya puestas en inspecciones no cambian.
/// </summary>
[Table("firmas_guardadas")]
public class FirmaGuardada : IAuditable
{
    public long Id { get; set; }
    public long PersonalId { get; set; }
    public Personal? Personal { get; set; }
    /// <summary>Usuario que la guardó (la propia persona).</summary>
    public long UserId { get; set; }
    /// <summary>Imagen de la firma en base64 (data URL PNG o JPEG).</summary>
    public string Firma { get; set; } = string.Empty;
    public DateTime ConsentimientoAt { get; set; }
    [MaxLength(20)] public string ConsentimientoVersion { get; set; } = string.Empty;
    [MaxLength(64)] public string? ConsentimientoIp { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>Historial de lo que se hizo con cada inspección. Solo se agrega; nunca se edita ni se borra desde la app.</summary>
[Table("auditoria_inspecciones")]
public class AuditoriaInspeccion
{
    public long Id { get; set; }
    public long InspeccionId { get; set; }
    public long? UserId { get; set; }
    /// <summary>Nombre del usuario en ese momento (por si luego cambia o se desactiva).</summary>
    [MaxLength(255)] public string? Usuario { get; set; }
    [MaxLength(40)] public string Accion { get; set; } = string.Empty;
    /// <summary>Qué cambió, en texto legible (una línea por cambio).</summary>
    public string? Detalle { get; set; }
    [MaxLength(64)] public string? Ip { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Responsables del sistema: correos que reciben el reporte diario y los avisos de salud de la app
/// (Mantenimiento → Responsables del sistema). Sin ninguno activo se usa Salud:Destinatarios y, si
/// tampoco hay, los administradores.
/// </summary>
[Table("destinatarios_sistema")]
public class DestinatarioSistema : IAuditable
{
    public long Id { get; set; }
    [MaxLength(250)] public string Email { get; set; } = string.Empty;
    [MaxLength(150)] public string? Nombre { get; set; }
    public bool Activo { get; set; } = true;
    /// <summary>Recibe el reporte diario y los avisos de salud de la app.</summary>
    public bool ReporteSistema { get; set; } = true;
    /// <summary>Recibe los avisos de botiquines (no conforme y vencimientos).</summary>
    public bool AvisosBotiquin { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

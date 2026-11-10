namespace Insst.Api.Models;

/// <summary>Entidad con fechas de creación y actualización, que el DbContext rellena en UTC.</summary>
public interface IAuditable
{
    DateTime? CreatedAt { get; set; }
    DateTime? UpdatedAt { get; set; }
}

/// <summary>Entidad con borrado lógico: las consultas la ocultan mientras DeletedAt tenga valor.</summary>
public interface ISoftDelete
{
    DateTime? DeletedAt { get; set; }
}

/// <summary>Base de las tablas que tienen id, fechas de auditoría y borrado lógico.</summary>
public abstract class EntidadBase : IAuditable, ISoftDelete
{
    public long Id { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}

/// <summary>Base de las tablas hijas que la app crea sin conexión y identifica por local_id (UUID).</summary>
public abstract class EntidadOffline : EntidadBase
{
    public string LocalId { get; set; } = string.Empty;
}

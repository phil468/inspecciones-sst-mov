using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Insst.Api.Models;

[Table("users")]
public class User : IAuditable
{
    public long Id { get; set; }
    public long? PersonalId { get; set; }
    public Personal? Personal { get; set; }
    [MaxLength(255)] public string Name { get; set; } = string.Empty;
    [MaxLength(255)] public string Email { get; set; } = string.Empty;
    [MaxLength(255)] public string? MicrosoftId { get; set; }
    public string? Avatar { get; set; }
    public bool Activo { get; set; } = true;
    public DateTime? EmailVerifiedAt { get; set; }
    /// <summary>Hash bcrypt heredado de Laravel; se seguirá validando en C#.</summary>
    [MaxLength(255)] public string Password { get; set; } = string.Empty;
    [MaxLength(100)] public string? RememberToken { get; set; }
    /// <summary>Correo que tenía antes de pasar a otra persona (el reemplazo de un cesado). Su historial sigue aquí.</summary>
    [MaxLength(255)] public string? EmailAnterior { get; set; }
    /// <summary>Contraseña temporal (usuarios de otros dominios): debe cambiarla al entrar.</summary>
    public bool DebeCambiarClave { get; set; }
    /// <summary>Cuenta de emergencia: puede entrar con contraseña aunque su correo sea corporativo.</summary>
    public bool Emergencia { get; set; }
    /// <summary>Cuándo se desactivó: se aceptan las inspecciones que registró antes, sin conexión.</summary>
    public DateTime? InactivadoAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<UserRole> UserRoles { get; set; } = [];
}

[Table("roles")]
public class Role : IAuditable
{
    public long Id { get; set; }
    [MaxLength(255)] public string Name { get; set; } = string.Empty;
    [MaxLength(255)] public string? Description { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<RolePermission> RolePermissions { get; set; } = [];
}

[Table("permissions")]
public class Permission : IAuditable
{
    public long Id { get; set; }
    /// <summary>Formato "recurso.accion", por ejemplo "inspecciones.view".</summary>
    [MaxLength(255)] public string Name { get; set; } = string.Empty;
    [MaxLength(255)] public string? Description { get; set; }
    [MaxLength(255)] public string Resource { get; set; } = string.Empty;
    [MaxLength(255)] public string Action { get; set; } = string.Empty;
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("user_role")]
public class UserRole : IAuditable
{
    public long UserId { get; set; }
    public User? User { get; set; }
    public long RoleId { get; set; }
    public Role? Role { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("role_permission")]
public class RolePermission
{
    public long RoleId { get; set; }
    public Role? Role { get; set; }
    public long PermissionId { get; set; }
    public Permission? Permission { get; set; }
}

/// <summary>
/// Tokens de acceso de la app. Se conserva el formato de Laravel Sanctum
/// (el cliente recibe "id|texto" y aquí se guarda el SHA-256 del texto),
/// para que las sesiones abiertas sigan valiendo tras la migración.
/// </summary>
[Table("personal_access_tokens")]
public class PersonalAccessToken : IAuditable
{
    public long Id { get; set; }
    [MaxLength(255)] public string TokenableType { get; set; } = string.Empty;
    public long TokenableId { get; set; }
    [MaxLength(255)] public string Name { get; set; } = string.Empty;
    [MaxLength(64)] public string Token { get; set; } = string.Empty;
    public string? Abilities { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>Token guardado de la API externa de personal (no es un token de usuarios de la app).</summary>
[Table("api_tokens")]
public class ApiToken : IAuditable
{
    public long Id { get; set; }
    public long? UserId { get; set; }
    public string AccessToken { get; set; } = string.Empty;
    [MaxLength(50)] public string TokenType { get; set; } = "Bearer";
    public DateTime ExpiresAt { get; set; }
    public string? RefreshToken { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("push_notification_tokens")]
public class PushNotificationToken : IAuditable
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public User? User { get; set; }
    [MaxLength(500)] public string Token { get; set; } = string.Empty;
    [MaxLength(255)] public string Platform { get; set; } = string.Empty;
    [MaxLength(255)] public string? DeviceId { get; set; }
    public bool Active { get; set; } = true;
    public DateTime? LastUsedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

using Insst.Api.Models;

namespace Insst.Api.Dtos;

// Mismo JSON que devolvía Laravel para el usuario ($user->load('roles.permissions', 'personal')).
// El serializador convierte los nombres a snake_case. Nunca incluye password ni remember_token.

public record PivotUserRole(long UserId, long RoleId);
public record PivotRolePermission(long RoleId, long PermissionId);

public record PermissionDto(
    long Id, string Name, string? Description, string Resource, string Action,
    DateTime? CreatedAt, DateTime? UpdatedAt, PivotRolePermission Pivot);

public record RoleDto(
    long Id, string Name, string? Description, DateTime? CreatedAt, DateTime? UpdatedAt,
    PivotUserRole Pivot, List<PermissionDto> Permissions);

public record PersonalDto(
    long Id, string? Dni, string? Name, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno,
    long? EmpresaId, long? AreaId, long? CargoId, long? TipoDeTrabajadorId, long? TipoDePersonalId,
    long? PlanillaId, long? ReportaA, string? CorreoEmpresa, string? CelularEmpresa, string? Genero,
    string? Sexo, DateOnly? FechaIngreso, DateOnly? FechaCese, bool Estado, bool Inspector,
    bool Seleccionado, bool Cesado, bool? Importado, DateTime? CreatedAt, DateTime? UpdatedAt,
    DateTime? DeletedAt)
{
    public static PersonalDto Desde(Personal p) => new(
        p.Id, p.Dni, p.Name, p.Nombres, p.ApellidoPaterno, p.ApellidoMaterno, p.EmpresaId, p.AreaId,
        p.CargoId, p.TipoDeTrabajadorId, p.TipoDePersonalId, p.PlanillaId, p.ReportaA, p.CorreoEmpresa,
        p.CelularEmpresa, p.Genero, p.Sexo, p.FechaIngreso, p.FechaCese, p.Estado != 0, p.Inspector,
        p.Seleccionado != 0, p.Cesado != 0, p.Importado is null ? null : p.Importado != 0, p.CreatedAt,
        p.UpdatedAt, p.DeletedAt);
}

public record UsuarioDto(
    long Id, long? PersonalId, string Name, string Email, string? MicrosoftId, string? Avatar, bool Activo,
    DateTime? EmailVerifiedAt, DateTime? CreatedAt, DateTime? UpdatedAt, List<RoleDto> Roles)
{
    /// <summary>Solo se incluye en el login, como en Laravel. Con null no se escribe en el JSON.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PersonalDto? Personal { get; init; }

    /// <summary>Entró con una contraseña temporal: la app lo lleva a cambiarla.</summary>
    public bool DebeCambiarClave { get; init; }

    /// <summary>Requiere el usuario cargado con UserRoles.Role.RolePermissions.Permission (y Personal si se pide).</summary>
    public static UsuarioDto Desde(User u, bool incluirPersonal) => new(
        u.Id, u.PersonalId, u.Name, u.Email, u.MicrosoftId, u.Avatar, u.Activo, u.EmailVerifiedAt,
        u.CreatedAt, u.UpdatedAt,
        u.UserRoles.Where(ur => ur.Role is not null).OrderBy(ur => ur.RoleId).Select(ur => new RoleDto(
            ur.Role!.Id, ur.Role.Name, ur.Role.Description, ur.Role.CreatedAt, ur.Role.UpdatedAt,
            new PivotUserRole(ur.UserId, ur.RoleId),
            ur.Role.RolePermissions.Where(rp => rp.Permission is not null).OrderBy(rp => rp.PermissionId)
                .Select(rp => new PermissionDto(
                    rp.Permission!.Id, rp.Permission.Name, rp.Permission.Description, rp.Permission.Resource,
                    rp.Permission.Action, rp.Permission.CreatedAt, rp.Permission.UpdatedAt,
                    new PivotRolePermission(rp.RoleId, rp.PermissionId)))
                .ToList()))
            .ToList())
    {
        Personal = incluirPersonal && u.Personal is not null ? PersonalDto.Desde(u.Personal) : null,
        DebeCambiarClave = u.DebeCambiarClave,
    };
}

public record LoginRequest(string? Email, string? Password);
public record CambiarClaveRequest(string? Actual, string? Nueva);
public record CheckPermissionRequest(string? Permission);

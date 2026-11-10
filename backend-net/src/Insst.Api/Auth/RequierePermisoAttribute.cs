using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Insst.Api.Auth;

/// <summary>
/// Exige al menos uno de los permisos indicados, como el middleware "permission:" de Laravel.
/// Se usa junto con [Authorize], que ya garantiza un usuario autenticado.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public class RequierePermisoAttribute(params string[] permisos) : Attribute, IAuthorizationFilter
{
    public string[] Permisos { get; } = permisos;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true) return; // [Authorize] responde 401

        if (!Permisos.Any(user.TienePermiso))
        {
            context.Result = new ObjectResult(new
            {
                success = false,
                message = "No tienes permiso para realizar esta acción",
                required_permission = string.Join('|', Permisos),
            })
            { StatusCode = StatusCodes.Status403Forbidden };
        }
    }
}

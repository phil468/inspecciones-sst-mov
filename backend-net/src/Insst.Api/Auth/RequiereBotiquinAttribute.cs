using Insst.Api.Data;
using Insst.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Insst.Api.Auth;

/// <summary>
/// Deja pasar a quien tiene alguno de los permisos indicados o, si no, a quien fue habilitado
/// temporalmente para inspeccionar botiquines. En el segundo caso el controlador debe limitarse
/// a los botiquines de <see cref="HabilitacionesBotiquin.Alcance"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class RequiereBotiquinAttribute(params string[] permisos) : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        if (http.User.Identity?.IsAuthenticated != true) return; // [Authorize] responde 401
        if (permisos.Any(http.User.TienePermiso)) return;

        var db = http.RequestServices.GetRequiredService<AppDbContext>();
        var reloj = http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        var alcance = await HabilitacionesBotiquin.DeUsuarioAsync(db, http.User.UserId(),
            EstadosHallazgo.HoyLima(reloj), http.RequestAborted);
        if (alcance is not null)
        {
            http.Items[HabilitacionesBotiquin.ClaveAlcance] = alcance;
            return;
        }
        context.Result = new ObjectResult(new
        {
            success = false,
            message = "No tienes permiso para realizar esta acción",
            required_permission = string.Join('|', permisos),
        })
        { StatusCode = StatusCodes.Status403Forbidden };
    }
}

using Insst.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Insst.Api.Services;

/// <summary>
/// Conexión permanente con cada app abierta (SignalR, en /hubs/avisos). El servidor solo manda
/// avisos sin datos; la app reacciona pidiendo lo que corresponde con las rutas normales, que ya
/// aplican los permisos y la visibilidad. Así un aviso nunca expone información.
/// </summary>
[Authorize]
public class AvisosHub : Hub
{
    public static string GrupoUsuario(long userId) => "usuario:" + userId;

    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, GrupoUsuario(Context.User!.UserId()));
        await base.OnConnectedAsync();
    }
}

public interface IAvisosEnVivo
{
    /// <summary>Alguna inspección cambió: cada app descarga solo los cambios que puede ver.</summary>
    Task InspeccionesCambiaronAsync();

    /// <summary>Se cerraron sesiones de un usuario: sus apps comprueban si la suya sigue vigente.</summary>
    Task RevisarSesionAsync(long userId);
}

public class AvisosEnVivo(IHubContext<AvisosHub> hub, ILogger<AvisosEnVivo> log) : IAvisosEnVivo
{
    public Task InspeccionesCambiaronAsync() => Enviar(hub.Clients.All, "inspecciones");

    public Task RevisarSesionAsync(long userId) => Enviar(hub.Clients.Group(AvisosHub.GrupoUsuario(userId)), "sesion");

    /// <summary>Un aviso que no llega no debe hacer fallar la operación: la app igual sincroniza cada cierto tiempo.</summary>
    private async Task Enviar(IClientProxy destino, string aviso)
    {
        try
        {
            await destino.SendAsync(aviso);
        }
        catch (Exception e)
        {
            log.LogWarning(e, "No se pudo enviar el aviso en vivo {Aviso}", aviso);
        }
    }
}

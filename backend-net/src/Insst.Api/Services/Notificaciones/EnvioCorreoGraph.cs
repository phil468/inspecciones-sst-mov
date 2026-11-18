using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Insst.Api.Services.Entra;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Insst.Api.Services.Notificaciones;

/// <summary>
/// Envío por Microsoft Graph (POST /users/{remitente}/sendMail) con un token de aplicación. Manda el
/// mensaje MIME tal cual lo arma <see cref="PlantillaCorreo"/> (con el logo incrustado), así que el
/// correo es el mismo que por SMTP. Queda una copia en "Elementos enviados" del buzón remitente.
/// </summary>
public class EnvioCorreoGraph(HttpClient http, TokensMicrosoft tokens, IOptions<OpcionesCorreo> opciones) : IEnvioCorreo
{
    public const string UrlGraph = "https://graph.microsoft.com/v1.0";
    private readonly OpcionesGraph op = opciones.Value.Graph;

    public bool Configurado => op.Configurado;

    public async Task EnviarAsync(MimeMessage mensaje, CancellationToken ct)
    {
        if (!op.Configurado) throw new InvalidOperationException("El envío por Microsoft Graph no está configurado.");

        var token = await tokens.ObtenerAsync(new CredencialApp(op.TenantId, op.ClientId, op.ClientSecret), ct);
        using var mime = new MemoryStream();
        await mensaje.WriteToAsync(mime, ct);

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{UrlGraph}/users/{Uri.EscapeDataString(op.Remitente!)}/sendMail")
        {
            Content = new StringContent(Convert.ToBase64String(mime.ToArray()), Encoding.ASCII, "text/plain"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await http.SendAsync(req, ct);
        if (res.IsSuccessStatusCode) return;

        var detalle = await res.Content.ReadAsStringAsync(ct);
        throw new InvalidOperationException(res.StatusCode switch
        {
            HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized =>
                $"Graph rechazó el envío ({(int)res.StatusCode}): la app no tiene el permiso Mail.Send de aplicación o no puede enviar desde {op.Remitente}.",
            HttpStatusCode.NotFound => $"Graph no encontró el buzón remitente {op.Remitente}.",
            _ => $"Graph respondió {(int)res.StatusCode}: {Recortar(detalle)}",
        });
    }

    private static string Recortar(string texto) => texto.Length <= 300 ? texto : texto[..300] + "…";
}

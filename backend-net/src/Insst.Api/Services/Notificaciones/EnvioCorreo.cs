using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Insst.Api.Services.Notificaciones;

public interface IEnvioCorreo
{
    bool Configurado { get; }
    Task EnviarAsync(MimeMessage mensaje, CancellationToken ct);
}

/// <summary>Envío por SMTP con MailKit. Abre una conexión por correo, como el mailer de Laravel.</summary>
public class EnvioCorreoSmtp(IOptions<OpcionesCorreo> opciones) : IEnvioCorreo
{
    private readonly OpcionesCorreo op = opciones.Value;

    public bool Configurado => op.Configurado;

    public async Task EnviarAsync(MimeMessage mensaje, CancellationToken ct)
    {
        if (!op.Configurado) throw new InvalidOperationException("El servidor de correo no está configurado.");

        var seguridad = op.Seguridad.ToLowerInvariant() switch
        {
            "none" => SecureSocketOptions.None,
            "starttls" => SecureSocketOptions.StartTls,
            "sslonconnect" or "ssl" or "tls" => SecureSocketOptions.SslOnConnect,
            _ => SecureSocketOptions.Auto,
        };

        using var smtp = new SmtpClient { Timeout = 30_000 };
        await smtp.ConnectAsync(op.Host!, op.Puerto, seguridad, ct);
        if (!string.IsNullOrEmpty(op.Usuario))
            await smtp.AuthenticateAsync(op.Usuario, op.Clave ?? string.Empty, ct);
        await smtp.SendAsync(mensaje, ct);
        await smtp.DisconnectAsync(true, ct);
    }
}

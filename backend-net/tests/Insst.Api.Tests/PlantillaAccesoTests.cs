using Insst.Api.Services.Notificaciones;
using MimeKit;

namespace Insst.Api.Tests;

/// <summary>Correo con la contraseña temporal: mismo diseño que los avisos, textos según el caso y datos escapados.</summary>
public class PlantillaAccesoTests
{
    [Fact]
    public void Primer_acceso_trae_logo_usuario_clave_y_enlace_al_login()
    {
        var m = PlantillaCorreo.CrearAcceso("ana@proveedor.test", "Ana <Pérez>", "ana@proveedor.test", "Ab3dEf7hJk",
            "https://sst.movitecnica.pe/", reenvio: false, "noreply@movitecnica.com.pe", "Inspecciones SST");

        Assert.Equal("[Inspecciones SST] Tu acceso al sistema", m.Subject);
        var html = m.HtmlBody;
        Assert.Contains("Tu acceso al sistema", html);
        Assert.Contains("Ab3dEf7hJk", html);
        Assert.Contains("https://sst.movitecnica.pe/login", html);
        Assert.Contains("Ana &lt;Pérez&gt;", html);
        Assert.DoesNotContain("Ana <Pérez>", html);
        Assert.Contains("Ab3dEf7hJk", m.TextBody);
        // El logo va incrustado (cid), como en los avisos de inspección.
        Assert.Contains(m.BodyParts, p => p is MimePart { ContentType.MimeType: "image/png" });
        Assert.Contains("cid:", html);

        var vista = Environment.GetEnvironmentVariable("INSST_VISTA_CORREO");
        if (!string.IsNullOrEmpty(vista)) File.WriteAllText(vista, html.Replace("cid:", "logo-movitecnica.png#"));
    }

    [Fact]
    public void Reenvio_dice_que_es_una_nueva_contrasena()
    {
        var m = PlantillaCorreo.CrearAcceso("ana@proveedor.test", "Ana", "ana@proveedor.test", "Zz9yXx8wVv",
            "http://localhost:8101", reenvio: true, "noreply@movitecnica.com.pe", "Inspecciones SST");

        Assert.Equal("[Inspecciones SST] Tu nueva contraseña temporal", m.Subject);
        Assert.Contains("Nueva contraseña temporal", m.HtmlBody);
        Assert.Contains("La anterior ya no funciona", m.HtmlBody);
    }
}

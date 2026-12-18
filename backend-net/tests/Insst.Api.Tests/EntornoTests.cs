using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Services.Notificaciones;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace Insst.Api.Tests;

/// <summary>Como el sitio de pruebas: "Entorno": "Pruebas".</summary>
public class ApiEntornoPruebasFactory : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Entorno", "Pruebas");
    }
}

/// <summary>Entorno de pruebas: health lo informa y los correos se marcan y se pueden redirigir.</summary>
[Collection("api")]
public class EntornoTests(ApiEntornoPruebasFactory pruebas, ApiFactory produccion)
    : IClassFixture<ApiEntornoPruebasFactory>, IClassFixture<ApiFactory>
{
    private static MimeMessage Correo()
    {
        var m = new MimeMessage { Subject = "[Inspecciones SST] Inspección no conforme" };
        m.From.Add(MailboxAddress.Parse("no-reply@movitecnica.pe"));
        m.To.Add(MailboxAddress.Parse("supervisor@movitecnica.pe"));
        m.Cc.Add(MailboxAddress.Parse("ssomac@movitecnica.pe"));
        m.Body = new BodyBuilder { HtmlBody = "<html><body style=\"margin:0\"><p>Hola</p></body></html>", TextBody = "Hola" }.ToMessageBody();
        return m;
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("Produccion", null)]
    [InlineData("Producción", null)]
    [InlineData("Pruebas", "Pruebas")]
    public void El_entorno_solo_existe_fuera_de_produccion(string? valor, string? esperado)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Entorno"] = valor }).Build();
        Assert.Equal(esperado, EntornoApp.Nombre(config));
    }

    [Fact]
    public void Marca_el_asunto_y_el_cuerpo_sin_cambiar_destinatarios()
    {
        var m = Correo();
        EnvioCorreoEntorno.Marcar(m, "Pruebas", []);

        Assert.Equal("[PRUEBAS] [Inspecciones SST] Inspección no conforme", m.Subject);
        Assert.Equal("supervisor@movitecnica.pe", Assert.Single(m.To.Mailboxes).Address);
        Assert.Single(m.Cc.Mailboxes);
        Assert.Contains("<body style=\"margin:0\"><div", m.HtmlBody);
        Assert.Contains("Entorno de pruebas: este correo es de prueba", m.HtmlBody);
        Assert.StartsWith("Entorno de pruebas", m.TextBody);
        Assert.DoesNotContain("Iba dirigido", m.HtmlBody);
    }

    [Fact]
    public void Con_SoloPara_va_solo_a_esa_lista_y_dice_a_quien_iba()
    {
        var m = Correo();
        EnvioCorreoEntorno.Marcar(m, "Pruebas", ["pruebas@movitecnica.pe", " "]);

        Assert.Equal("pruebas@movitecnica.pe", Assert.Single(m.To.Mailboxes).Address);
        Assert.Empty(m.Cc.Mailboxes);
        Assert.Empty(m.Bcc.Mailboxes);
        Assert.Contains("Iba dirigido a: supervisor@movitecnica.pe, ssomac@movitecnica.pe.", m.HtmlBody);
    }

    [Fact]
    public void No_repite_la_etiqueta_en_un_reintento()
    {
        var m = Correo();
        EnvioCorreoEntorno.Marcar(m, "Pruebas", []);
        EnvioCorreoEntorno.Marcar(m, "Pruebas", []);
        Assert.StartsWith("[PRUEBAS] [Inspecciones", m.Subject);
    }

    [Fact]
    public async Task En_produccion_el_correo_sale_igual()
    {
        var real = new CorreoEnMemoria();
        var config = new ConfigurationBuilder().Build();
        var envio = new EnvioCorreoEntorno(real, config, Microsoft.Extensions.Options.Options.Create(new OpcionesCorreo { SoloPara = ["x@y.pe"] }));
        await envio.EnviarAsync(Correo(), CancellationToken.None);

        var enviado = Assert.Single(real.Enviados);
        Assert.Equal("[Inspecciones SST] Inspección no conforme", enviado.Subject);
        Assert.Equal("supervisor@movitecnica.pe", Assert.Single(enviado.To.Mailboxes).Address);
    }

    [Fact]
    public async Task Health_informa_el_entorno()
    {
        var enPruebas = await pruebas.CreateClient().GetFromJsonAsync<JsonElement>("/api/health");
        Assert.Equal("Pruebas", enPruebas.GetProperty("entorno").GetString());

        var enProduccion = await produccion.CreateClient().GetFromJsonAsync<JsonElement>("/api/health");
        Assert.Equal(JsonValueKind.Null, enProduccion.GetProperty("entorno").ValueKind);
    }

    [Fact]
    public void La_app_de_pruebas_vuelve_a_su_propio_enlace()
    {
        Assert.Equal("pe.movitecnica.inspeccionessst://", Insst.Api.Controllers.MicrosoftController.EnlaceAppDe(null));
        Assert.Equal("pe.movitecnica.inspeccionessst.pruebas://", Insst.Api.Controllers.MicrosoftController.EnlaceAppDe("Pruebas"));
    }

    [Fact]
    public void El_envio_registrado_pasa_por_el_entorno()
    {
        using var scope = pruebas.Services.CreateScope();
        Assert.IsType<EnvioCorreoEntorno>(scope.ServiceProvider.GetRequiredService<IEnvioCorreo>());
    }
}

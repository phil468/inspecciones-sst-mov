using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace Insst.Api.Tests;

/// <summary>API con una app Ionic de prueba en wwwroot, como queda en IIS.</summary>
public class ApiConAppWebFactory : ApiFactory
{
    public static readonly string CarpetaWeb = Path.Combine(Path.GetTempPath(), "insst-pruebas-wwwroot");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(Path.Combine(CarpetaWeb, "assets"));
        File.WriteAllText(Path.Combine(CarpetaWeb, "index.html"), "<!doctype html><title>app</title>");
        File.WriteAllText(Path.Combine(CarpetaWeb, "assets", "logo.txt"), "logo");
        base.ConfigureWebHost(builder);
        builder.UseWebRoot(CarpetaWeb);
    }
}

/// <summary>La API sirve la app compilada y deja que Angular resuelva sus rutas.</summary>
[Collection("api")]
public class AppWebTests(ApiConAppWebFactory factory) : IClassFixture<ApiConAppWebFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("/")]
    [InlineData("/personal")]
    [InlineData("/inspecciones/editar/12")]
    public async Task Las_rutas_de_la_app_devuelven_index_sin_cache(string ruta)
    {
        var res = await _client.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/html", res.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", res.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Los_archivos_de_la_app_se_sirven_tal_cual()
    {
        var res = await _client.GetAsync("/assets/logo.txt");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("logo", await res.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/assets/no-existe.png")).StatusCode);
    }

    [Theory]
    [InlineData("/api/no-existe")]
    [InlineData("/api/v1/no-existe")]
    [InlineData("/api")]
    [InlineData("/hubs/otro")]
    public async Task Una_ruta_de_api_inexistente_no_devuelve_la_app(string ruta)
    {
        var res = await _client.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task La_api_sigue_respondiendo()
    {
        var res = await _client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/json", res.Content.Headers.ContentType?.MediaType);
    }
}

/// <summary>Como queda con HTTP.sys en el servidor: HTTPS solo para el dominio público.</summary>
public class ApiConDominioHttpsFactory : ApiFactory
{
    public const string Dominio = "sst.ejemplo.pe";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("HttpSys:DominioHttps", Dominio);
    }
}

[Collection("api")]
public class RedireccionHttpsTests(ApiConDominioHttpsFactory factory) : IClassFixture<ApiConDominioHttpsFactory>
{
    private readonly HttpClient _client = factory.CreateClient(
        new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task El_dominio_publico_por_http_pasa_a_https_conservando_ruta_y_metodo()
    {
        var pedido = new HttpRequestMessage(HttpMethod.Post, "http://" + ApiConDominioHttpsFactory.Dominio + "/api/v1/auth/login?x=1");
        var res = await _client.SendAsync(pedido);
        Assert.Equal(HttpStatusCode.TemporaryRedirect, res.StatusCode);
        Assert.Equal("https://" + ApiConDominioHttpsFactory.Dominio + "/api/v1/auth/login?x=1", res.Headers.Location?.ToString());
    }

    [Fact]
    public async Task La_ip_interna_por_http_no_se_redirige()
    {
        var res = await _client.GetAsync("http://192.168.200.71:8006/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task El_dominio_publico_por_https_responde()
    {
        var res = await _client.GetAsync("https://" + ApiConDominioHttpsFactory.Dominio + "/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }
}

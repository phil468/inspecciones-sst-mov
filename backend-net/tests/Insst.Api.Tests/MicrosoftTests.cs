using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services.Entra;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Insst.Api.Tests;

/// <summary>Microsoft simulado: cada código devuelve la identidad que la prueba registró.</summary>
public class MicrosoftFalso : IClienteMicrosoft
{
    private readonly ConcurrentDictionary<string, (string Nonce, string Desafio)> _pedidos = new();
    public ConcurrentDictionary<string, IdentidadMicrosoft> Codigos { get; } = new();

    public string UrlAutorizacion(string state, string nonce, string codeChallenge)
    {
        _pedidos[state] = (nonce, codeChallenge);
        return "https://login.prueba.test/authorize?state=" + Uri.EscapeDataString(state);
    }

    public Task<IdentidadMicrosoft> CanjearCodigoAsync(string code, string codeVerifier, string nonce, CancellationToken ct)
    {
        // Como Microsoft: el verificador PKCE debe corresponder al desafío y el nonce al pedido.
        var desafio = Base64Url.Codificar(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        if (!_pedidos.Values.Any(p => p.Desafio == desafio && p.Nonce == nonce)) throw new ErrorMicrosoft("PKCE o nonce inválido.");
        return Codigos.TryGetValue(code, out var id) ? Task.FromResult(id) : throw new ErrorMicrosoft("Código desconocido.");
    }

    public string NonceDe(string state) => _pedidos[state].Nonce;
}

public class ApiMicrosoftFactory : ApiSinLimiteFactory
{
    public const string Tenant = "11111111-2222-3333-4444-555555555555";
    public const string App = "https://app.prueba.test";
    public MicrosoftFalso Microsoft { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Microsoft:TenantId", Tenant);
        builder.UseSetting("Microsoft:ClientId", "cliente-de-prueba");
        builder.UseSetting("Microsoft:ClientSecret", "clave-de-prueba");
        builder.UseSetting("Microsoft:RedirectUri", "https://api.prueba.test/api/v1/auth/microsoft/callback");
        builder.UseSetting("Microsoft:FrontendUrl", App);
        builder.UseSetting("Microsoft:DominiosPermitidos:0", "empresa.test");
        builder.UseSetting("Microsoft:LimitePorMinuto", "1000");
        builder.ConfigureTestServices(s =>
        {
            s.RemoveAll<IClienteMicrosoft>();
            s.AddSingleton<IClienteMicrosoft>(Microsoft);
        });
    }
}

[Collection("api")]
public class MicrosoftTests : IClassFixture<ApiMicrosoftFactory>
{
    private readonly ApiMicrosoftFactory _factory;
    private readonly HttpClient _client;

    public MicrosoftTests(ApiMicrosoftFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    /// <summary>Pide la dirección de Microsoft y devuelve el state que viaja en ella.</summary>
    private async Task<string> Iniciar(string? returnUrl = null, string? app = null)
    {
        var parametros = new List<string>();
        if (returnUrl is not null) parametros.Add("returnUrl=" + Uri.EscapeDataString(returnUrl));
        if (app is not null) parametros.Add("app=" + Uri.EscapeDataString(app));
        var url = "/api/v1/auth/microsoft" + (parametros.Count == 0 ? "" : "?" + string.Join('&', parametros));
        var json = await _client.GetFromJsonAsync<JsonElement>(url);
        Assert.True(json.GetProperty("success").GetBoolean());
        var destino = new Uri(json.GetProperty("redirect_url").GetString()!);
        return HttpUtility.ParseQueryString(destino.Query)["state"]!;
    }

    private async Task<Uri> Volver(string state, string code)
    {
        var res = await _client.GetAsync($"/api/v1/auth/microsoft/callback?code={code}&state={Uri.EscapeDataString(state)}");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        return res.Headers.Location!;
    }

    private static string? Parametro(Uri uri, string nombre) => HttpUtility.ParseQueryString(uri.Query)[nombre];

    private string Codigo(string oid, string? email, string nombre = "Persona Microsoft")
    {
        var code = Guid.NewGuid().ToString("N");
        _factory.Microsoft.Codigos[code] = new IdentidadMicrosoft(oid, email, nombre);
        return code;
    }

    private async Task<User> Usuario(string email)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking()
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role).SingleAsync(u => u.Email == email);
    }

    /// <summary>Solo entra con Microsoft quien está en el personal con ese correo.</summary>
    private async Task ConPersonal(string email, string nombre = "Ficha De Personal")
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Personal.AnyAsync(p => p.CorreoEmpresa == email)) return;
        db.Personal.Add(new Personal
        {
            Dni = "MS" + Math.Abs(email.GetHashCode()).ToString()[..6], Nombres = nombre, Name = nombre, CorreoEmpresa = email,
            EmpresaId = await db.Empresas.Select(e => e.Id).FirstAsync(),
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Sin_ficha_de_personal_no_entra_y_con_ficha_toma_su_nombre()
    {
        var destino = await Volver(await Iniciar(), Codigo("oid-sin-ficha", "sin.ficha@empresa.test"));
        Assert.Equal("/login", destino.AbsolutePath);
        Assert.Equal("sin_personal", Parametro(destino, "error"));

        await ConPersonal("con.ficha@empresa.test", "Nombre De La Ficha");
        destino = await Volver(await Iniciar(), Codigo("oid-con-ficha", "con.ficha@empresa.test", "Nombre En Microsoft"));
        Assert.Equal("/auth/callback", destino.AbsolutePath);
        var u = await Usuario("con.ficha@empresa.test");
        Assert.Equal("Nombre De La Ficha", u.Name);
        Assert.NotNull(u.PersonalId);
    }

    [Fact]
    public async Task Sin_configurar_responde_501()
    {
        using var factory = new ApiSinLimiteFactory();
        var res = await factory.CreateClient().GetAsync("/api/v1/auth/microsoft");
        Assert.Equal(HttpStatusCode.NotImplemented, res.StatusCode);
    }

    [Fact]
    public async Task Primera_vez_crea_la_cuenta_con_rol_Personal_y_la_sesion_se_canjea_una_sola_vez()
    {
        await ConPersonal("nueva@empresa.test", "Nueva Persona");
        var state = await Iniciar("/mis-inspecciones/5");
        var destino = await Volver(state, Codigo("oid-nueva", "nueva@empresa.test", "Nueva Persona"));

        Assert.Equal(ApiMicrosoftFactory.App + "/auth/callback", destino.GetLeftPart(UriPartial.Path));
        Assert.Equal("/mis-inspecciones/5", Parametro(destino, "returnUrl"));
        var sesion = Parametro(destino, "session")!;

        var json = await _client.GetFromJsonAsync<JsonElement>($"/api/v1/auth/session?session={Uri.EscapeDataString(sesion)}");
        var data = json.GetProperty("data");
        Assert.Equal("nueva@empresa.test", data.GetProperty("user").GetProperty("email").GetString());
        Assert.Equal("oid-nueva", data.GetProperty("user").GetProperty("microsoft_id").GetString());
        Assert.Equal("Personal", data.GetProperty("user").GetProperty("roles")[0].GetProperty("name").GetString());

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(req)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/v1/auth/session?session={Uri.EscapeDataString(sesion)}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync("/api/v1/auth/session")).StatusCode);
    }

    [Fact]
    public async Task Desde_la_app_Android_vuelve_al_enlace_de_la_app()
    {
        await ConPersonal("movil@empresa.test", "Persona Movil");
        var destino = await Volver(await Iniciar(app: "android"), Codigo("oid-movil", "movil@empresa.test"));
        Assert.Equal("pe.movitecnica.inspeccionessst", destino.Scheme);
        Assert.Equal("pe.movitecnica.inspeccionessst://auth/callback", destino.GetLeftPart(UriPartial.Path));
        var sesion = Parametro(destino, "session")!;
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/v1/auth/session?session={Uri.EscapeDataString(sesion)}")).StatusCode);

        // Los errores también vuelven a la app.
        var error = await Volver(await Iniciar(app: "android"), Codigo("oid-sin-ficha", "nadie@empresa.test"));
        Assert.Equal("pe.movitecnica.inspeccionessst", error.Scheme);
        Assert.Equal("login", error.Host);
        Assert.Equal("sin_personal", Parametro(error, "error"));

        // Cualquier otro valor de «app» vuelve a la web.
        var web = await Volver(await Iniciar(app: "https://malo.test"), Codigo("oid-movil", "movil@empresa.test"));
        Assert.Equal(ApiMicrosoftFactory.App + "/auth/callback", web.GetLeftPart(UriPartial.Path));
    }

    [Fact]
    public async Task El_state_debe_ser_conocido_y_de_un_solo_uso()
    {
        var destino = await Volver("inventado", Codigo("oid-x", "x@empresa.test"));
        Assert.Equal("/login", destino.AbsolutePath);
        Assert.Equal("error_autenticacion", Parametro(destino, "error"));

        await ConPersonal("uso@empresa.test");
        var state = await Iniciar();
        Assert.Equal("/auth/callback", (await Volver(state, Codigo("oid-uso", "uso@empresa.test"))).AbsolutePath);
        Assert.Equal("error_autenticacion", Parametro(await Volver(state, Codigo("oid-uso", "uso@empresa.test")), "error"));

        // Microsoft respondió con error (por ejemplo, la persona canceló).
        state = await Iniciar();
        var res = await _client.GetAsync($"/api/v1/auth/microsoft/callback?error=access_denied&state={Uri.EscapeDataString(state)}");
        Assert.Equal("error_autenticacion", Parametro(res.Headers.Location!, "error"));
    }

    [Fact]
    public async Task ReturnUrl_solo_acepta_rutas_de_la_app()
    {
        await ConPersonal("retorno@empresa.test");
        foreach (var (pedida, esperada) in new[]
        {
            ("//malicioso.test/x", null), ("/\\malicioso.test", null), ("https://malicioso.test/x", null),
            (ApiMicrosoftFactory.App + "/home", ApiMicrosoftFactory.App + "/home"), ("/home", "/home"),
        })
        {
            var destino = await Volver(await Iniciar(pedida), Codigo("oid-retorno", "retorno@empresa.test"));
            Assert.Equal(esperada, Parametro(destino, "returnUrl"));
        }
    }

    [Fact]
    public async Task Una_cuenta_existente_se_vincula_por_correo_pero_no_si_ya_tiene_otra_identidad()
    {
        // Una cuenta creada con contraseña y sin microsoft_id: se vincula y conserva su rol.
        const string email = "vincular@prueba.test";
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!await db.Users.AnyAsync(u => u.Email == email))
            {
                var operador = await db.Roles.FirstOrDefaultAsync(r => r.Name == "Operador") ?? new Role { Name = "Operador" };
                db.Users.Add(new User { Name = "Por vincular", Email = email, Password = BaseDePruebaFixture.HashLaravel,
                    UserRoles = [new UserRole { Role = operador }] });
                await db.SaveChangesAsync();
            }
        }
        var destino = await Volver(await Iniciar(), Codigo("oid-vinculada", email, "Persona Vinculada"));
        Assert.Equal("/auth/callback", destino.AbsolutePath);
        var usuario = await Usuario(email);
        Assert.Equal("oid-vinculada", usuario.MicrosoftId);
        Assert.Equal("Persona Vinculada", usuario.Name);
        Assert.Equal("Operador", Assert.Single(usuario.UserRoles).Role!.Name);

        // Otra identidad de Microsoft con el mismo correo no se queda con la cuenta.
        destino = await Volver(await Iniciar(), Codigo("oid-intrusa", email));
        Assert.Equal("cuenta_no_autorizada", Parametro(destino, "error"));
        Assert.Equal("oid-vinculada", (await Usuario(email)).MicrosoftId);
    }

    [Fact]
    public async Task Usuario_inactivo_y_dominios_no_permitidos_no_entran()
    {
        var destino = await Volver(await Iniciar(), Codigo("oid-inactivo", BaseDePruebaFixture.EmailInactivo));
        Assert.Equal("usuario_inactivo", Parametro(destino, "error"));

        destino = await Volver(await Iniciar(), Codigo("oid-externa", "alguien@otra-empresa.test"));
        Assert.Equal("cuenta_no_autorizada", Parametro(destino, "error"));
        using var scope = _factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AnyAsync(u => u.Email == "alguien@otra-empresa.test"));
    }

    [Fact]
    public async Task El_reemplazo_de_un_cesado_entra_con_su_correo_y_recibe_un_usuario_nuevo()
    {
        const string email = "jefe.turno@empresa.test";
        long cesado, reemplazo, anterior;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Email == email || u.Email.StartsWith(email + "#")).ExecuteDeleteAsync();
            await db.Personal.IgnoreQueryFilters().Where(p => p.Dni == "MS-CESE-1" || p.Dni == "MS-CESE-2").ExecuteDeleteAsync();
            var empresa = await db.Empresas.Select(e => e.Id).FirstAsync();
            var fichaCesada = new Personal { Dni = "MS-CESE-1", Nombres = "Saliente", Name = "Tomás Saliente", EmpresaId = empresa, Cesado = 1 };
            var fichaNueva = new Personal { Dni = "MS-CESE-2", Nombres = "Nueva", Name = "Úrsula Nueva", CorreoEmpresa = email, EmpresaId = empresa };
            db.Personal.AddRange(fichaCesada, fichaNueva);
            await db.SaveChangesAsync();
            // El usuario del cesado quedó inactivo y vinculado a su cuenta de Microsoft.
            var u = new User { Name = "Tomás Saliente", Email = email, Password = BaseDePruebaFixture.HashLaravel, Activo = false,
                InactivadoAt = DateTime.UtcNow, PersonalId = fichaCesada.Id, MicrosoftId = "oid-saliente" };
            db.Users.Add(u);
            await db.SaveChangesAsync();
            (cesado, reemplazo, anterior) = (fichaCesada.Id, fichaNueva.Id, u.Id);
        }

        var destino = await Volver(await Iniciar(), Codigo("oid-reemplazo", email, "Úrsula En Microsoft"));
        Assert.Equal("/auth/callback", destino.AbsolutePath);

        var nuevo = await Usuario(email);
        Assert.NotEqual(anterior, nuevo.Id);
        Assert.Equal(reemplazo, nuevo.PersonalId);
        Assert.Equal("oid-reemplazo", nuevo.MicrosoftId);
        Assert.Equal("Úrsula Nueva", nuevo.Name);
        Assert.True(nuevo.Activo);
        Assert.False(nuevo.DebeCambiarClave); // entra con Microsoft
        using (var scope = _factory.Services.CreateScope())
        {
            var viejo = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.SingleAsync(u => u.Id == anterior);
            Assert.False(viejo.Activo);
            Assert.Equal(cesado, viejo.PersonalId); // su historial sigue siendo suyo
            Assert.Equal(email, viejo.EmailAnterior);
            Assert.Null(viejo.MicrosoftId);
        }

        // El cesado, con su cuenta de Microsoft de antes, ya no entra.
        destino = await Volver(await Iniciar(), Codigo("oid-saliente", "otro.correo@empresa.test"));
        Assert.Equal("/login", destino.AbsolutePath);
    }

    [Fact]
    public void El_id_token_debe_ser_del_tenant_la_app_y_el_pedido()
    {
        var cliente = new ClienteMicrosoft(new HttpClient(), Options.Create(new OpcionesMicrosoft
        {
            TenantId = ApiMicrosoftFactory.Tenant, ClientId = "cliente", ClientSecret = "x", RedirectUri = "https://api/cb",
        }));
        JsonElement Token(string tid, string aud, string nonce, long exp) => JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            iss = $"https://login.microsoftonline.com/{tid}/v2.0", aud, tid, nonce, exp, oid = "oid-1",
            preferred_username = "persona@empresa.test", name = "Persona",
        })).RootElement;
        var vigente = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds();

        var id = cliente.Validar(Token(ApiMicrosoftFactory.Tenant, "cliente", "n1", vigente), "n1");
        Assert.Equal(("oid-1", "persona@empresa.test"), (id.Oid, id.Email));

        Assert.Throws<ErrorMicrosoft>(() => cliente.Validar(Token(Guid.NewGuid().ToString(), "cliente", "n1", vigente), "n1"));
        Assert.Throws<ErrorMicrosoft>(() => cliente.Validar(Token(ApiMicrosoftFactory.Tenant, "otra-app", "n1", vigente), "n1"));
        Assert.Throws<ErrorMicrosoft>(() => cliente.Validar(Token(ApiMicrosoftFactory.Tenant, "cliente", "otro", vigente), "n1"));
        Assert.Throws<ErrorMicrosoft>(() => cliente.Validar(Token(ApiMicrosoftFactory.Tenant, "cliente", "n1",
            DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds()), "n1"));

        // Tenants genéricos: el servicio no se considera configurado.
        Assert.False(new OpcionesMicrosoft { TenantId = "common", ClientId = "c", ClientSecret = "s", RedirectUri = "https://a/b" }.Configurado);
    }
}

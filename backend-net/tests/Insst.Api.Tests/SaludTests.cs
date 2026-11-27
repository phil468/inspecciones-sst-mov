using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services.Entra;
using Insst.Api.Services.Salud;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Insst.Api.Tests;

/// <summary>Responde como Entra ID (token) y Microsoft Graph (sendMail) y guarda lo que recibe.</summary>
public class EntraYGraphFalsos : HttpMessageHandler
{
    public List<(string Url, string? Autorizacion, string Cuerpo)> Recibidas { get; } = [];

    /// <summary>Código AADSTS con el que responde el endpoint de tokens (null: entrega el token).</summary>
    public int? ErrorToken { get; set; }

    public string[] Roles { get; set; } = ["Mail.Send"];

    public static string Jwt(params string[] roles)
    {
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{B64("{\"alg\":\"none\"}")}.{B64(JsonSerializer.Serialize(new { roles }))}.firma";
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var cuerpo = req.Content is null ? string.Empty : await req.Content.ReadAsStringAsync(ct);
        lock (Recibidas) Recibidas.Add((req.RequestUri!.ToString(), req.Headers.Authorization?.ToString(), cuerpo));

        if (req.RequestUri!.Host == "login.microsoftonline.com")
        {
            if (ErrorToken is { } codigo)
                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = JsonContent.Create(new { error = "invalid_client", error_description = $"AADSTS{codigo}: ...", error_codes = new[] { codigo } }),
                };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { access_token = Jwt(Roles), expires_in = 3599, token_type = "Bearer" }),
            };
        }
        return new HttpResponseMessage(HttpStatusCode.Accepted);
    }
}

public class ApiConGraphFactory : ApiSinLimiteFactory
{
    public const string Remitente = "no-reply-ssomac@prueba.test";
    public const string Aviso = "avisos-salud@prueba.test";
    public EntraYGraphFalsos Microsoft { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Correo:Graph:TenantId", "11111111-2222-3333-4444-555555555555");
        builder.UseSetting("Correo:Graph:ClientId", "cliente-de-prueba");
        builder.UseSetting("Correo:Graph:ClientSecret", "secreto-de-prueba");
        builder.UseSetting("Correo:Graph:Remitente", Remitente);
        builder.UseSetting("Correo:Graph:SecretoVenceEl", DateTime.Today.AddDays(10).ToString("yyyy-MM-dd"));
        builder.UseSetting("Salud:Destinatarios:0", Aviso);
        builder.UseSetting("Salud:HorasEntreRevisiones", "0"); // las pruebas revisan a mano
        builder.ConfigureTestServices(s =>
        {
            s.AddHttpClient<TokensMicrosoft>().ConfigurePrimaryHttpMessageHandler(() => Microsoft);
            s.AddHttpClient<Insst.Api.Services.Notificaciones.EnvioCorreoGraph>().ConfigurePrimaryHttpMessageHandler(() => Microsoft);
        });
    }
}

[Collection("api")]
public class SaludTests : IClassFixture<ApiConGraphFactory>
{
    private const string EmailSofia = "sofia.salud@prueba.test";
    private readonly ApiConGraphFactory _factory;
    private readonly HttpClient _client;

    public SaludTests(ApiConGraphFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!db.Users.Any(u => u.Email == EmailSofia))
        {
            var permiso = db.Permissions.FirstOrDefault(p => p.Name == "roles.update")
                ?? new Permission { Name = "roles.update", Resource = "roles", Action = "update" };
            db.Users.Add(new User
            {
                Name = "Sofía", Email = EmailSofia, Password = BaseDePruebaFixture.HashLaravel,
                UserRoles = [new UserRole { Role = new Role { Name = "GestionDeRoles", RolePermissions = [new RolePermission { Permission = permiso }] } }],
            });
            db.SaveChanges();
        }
    }

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<HttpResponseMessage> Enviar(HttpMethod metodo, string url, string token)
    {
        using var req = new HttpRequestMessage(metodo, "/api/v1/" + url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    private static JsonElement Chequeo(JsonElement data, string clave) =>
        data.GetProperty("chequeos").EnumerateArray().Single(c => c.GetProperty("clave").GetString() == clave);

    [Fact]
    public async Task El_panel_avisa_que_el_secreto_del_correo_vence_pronto()
    {
        _factory.Microsoft.ErrorToken = null;
        var res = await Enviar(HttpMethod.Get, "salud", await Login(EmailSofia));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var correo = Chequeo(data, "correo");
        Assert.Equal("advertencia", correo.GetProperty("estado").GetString());
        Assert.Equal(10, correo.GetProperty("dias_restantes").GetInt32());
        Assert.Contains("vence en 10 días", correo.GetProperty("detalle").GetString());
        Assert.Equal("sin_configurar", Chequeo(data, "login_microsoft").GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Envia_el_correo_de_prueba_por_Microsoft_Graph_desde_el_buzon_remitente()
    {
        _factory.Microsoft.ErrorToken = null;
        var res = await Enviar(HttpMethod.Post, "salud/probar-correo", await Login(EmailSofia));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var envio = _factory.Microsoft.Recibidas.Last(r => r.Url.Contains("/sendMail"));
        Assert.Equal($"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(ApiConGraphFactory.Remitente)}/sendMail", envio.Url);
        Assert.StartsWith("Bearer ", envio.Autorizacion);
        var mime = Encoding.UTF8.GetString(Convert.FromBase64String(envio.Cuerpo));
        Assert.Contains("Subject: [Inspecciones SST] Correo de prueba", mime);
        Assert.Contains($"<{ApiConGraphFactory.Remitente}>", mime.Split('\n').Single(l => l.StartsWith("From:")));
        Assert.Contains($"To: {EmailSofia}", mime);
    }

    [Fact]
    public async Task Un_secreto_vencido_se_detecta_aunque_la_fecha_registrada_diga_otra_cosa()
    {
        _factory.Microsoft.ErrorToken = 7000222;
        try
        {
            var res = await Enviar(HttpMethod.Get, "salud", await Login(EmailSofia));
            var correo = Chequeo((await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data"), "correo");
            Assert.Equal("error", correo.GetProperty("estado").GetString());
            Assert.Contains("venció", correo.GetProperty("detalle").GetString());
        }
        finally { _factory.Microsoft.ErrorToken = null; }
    }

    [Fact]
    public async Task Sin_el_permiso_Mail_Send_lo_indica()
    {
        _factory.Microsoft.Roles = [];
        try
        {
            using var scope = _factory.Services.CreateScope();
            var chequeos = await scope.ServiceProvider.GetRequiredService<RevisionSalud>().RevisarAsync(default);
            var correo = chequeos.Single(c => c.clave == "correo");
            Assert.Equal("error", correo.estado);
            Assert.Contains("Mail.Send", correo.detalle);
        }
        finally { _factory.Microsoft.Roles = ["Mail.Send"]; }
    }

    [Fact]
    public async Task El_monitor_avisa_por_correo_una_sola_vez_por_problema()
    {
        _factory.Microsoft.ErrorToken = null;
        // Sin responsables del sistema activos se usa Salud:Destinatarios (la migración siembra uno).
        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<Insst.Api.Data.AppDbContext>().DestinatariosSistema
                .ExecuteUpdateAsync(d => d.SetProperty(x => x.Activo, false));
        var monitor = _factory.Services.GetRequiredService<MonitorSalud>();
        var antes = _factory.Microsoft.Recibidas.Count(r => r.Url.Contains("/sendMail"));

        var avisos = await monitor.RevisarYAvisarAsync(default);
        Assert.Contains(avisos, c => c.clave == "correo" && c.estado == "advertencia");
        var envio = _factory.Microsoft.Recibidas.Last(r => r.Url.Contains("/sendMail"));
        var mime = Encoding.UTF8.GetString(Convert.FromBase64String(envio.Cuerpo));
        Assert.Contains($"To: {ApiConGraphFactory.Aviso}", mime);

        // La segunda revisión, con el mismo problema, no vuelve a enviar.
        Assert.DoesNotContain(await monitor.RevisarYAvisarAsync(default), c => c.clave == "correo");
        Assert.Equal(antes + 1, _factory.Microsoft.Recibidas.Count(r => r.Url.Contains("/sendMail")));
    }

    [Fact]
    public async Task Solo_quien_administra_roles_o_usuarios_ve_la_salud()
    {
        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "salud", ana)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Post, "salud/probar-correo", ana)).StatusCode);
    }

    [Fact]
    public async Task Traduce_los_errores_de_Entra_ID()
    {
        var falso = new EntraYGraphFalsos { ErrorToken = 7000215 };
        var tokens = new TokensMicrosoft(new HttpClient(falso), Options.Create(new OpcionesMicrosoft()));
        var e = await Assert.ThrowsAsync<ErrorCredencial>(() => tokens.ObtenerAsync(new CredencialApp("t", "c", "otro"), default));
        Assert.True(e.SecretoVencidoOInvalido);
        Assert.Contains("no es válido", e.Message);
        Assert.Equal(["Mail.Send", "User.Read.All"], TokensMicrosoft.Roles(EntraYGraphFalsos.Jwt("Mail.Send", "User.Read.All")));
    }
}

/// <summary>Igual que <see cref="ApiConGraphFactory"/>, pero con la fecha de ejemplo sin reemplazar.</summary>
public class ApiConFechaDeEjemploFactory : ApiConGraphFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Correo:Graph:SecretoVenceEl", "AAAA-MM-DD");
    }
}

[Collection("api")]
public class SaludFechaInvalidaTests(ApiConFechaDeEjemploFactory factory) : IClassFixture<ApiConFechaDeEjemploFactory>
{
    [Fact]
    public async Task Una_fecha_mal_escrita_no_impide_que_la_app_arranque_y_se_avisa()
    {
        // En producción, "AAAA-MM-DD" sin reemplazar dejaba la app sin arrancar (error 500.30).
        var health = await factory.CreateClient().GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        using var scope = factory.Services.CreateScope();
        var correo = (await scope.ServiceProvider.GetRequiredService<RevisionSalud>().RevisarAsync(default)).Single(c => c.clave == "correo");
        Assert.Equal("advertencia", correo.estado);
        Assert.Contains("no es una fecha válida", correo.detalle);
    }

    [Theory]
    [InlineData("2027-05-18", true, "2027-05-18")]
    [InlineData("18/05/2027", true, "2027-05-18")]
    [InlineData("", true, null)]
    [InlineData("AAAA-MM-DD", false, null)]
    public void Lee_la_fecha_de_vencimiento(string texto, bool valida, string? esperada)
    {
        Assert.Equal(valida, RevisionSalud.Fecha(texto, out var fecha));
        Assert.Equal(esperada is null ? null : DateOnly.Parse(esperada), fecha);
    }
}

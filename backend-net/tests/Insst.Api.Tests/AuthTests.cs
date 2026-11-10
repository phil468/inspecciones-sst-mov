using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

[Collection("api")]
public class AuthTests : IClassFixture<ApiSinLimiteFactory>
{
    private readonly ApiSinLimiteFactory _factory;
    private readonly HttpClient _client;

    public AuthTests(ApiSinLimiteFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<(HttpStatusCode Status, JsonElement Json)> PostJson(string url, object body, string? token = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        return (res.StatusCode, await Leer(res));
    }

    private async Task<(HttpStatusCode Status, JsonElement Json)> Get(string url, string? token = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        return (res.StatusCode, await Leer(res));
    }

    private static async Task<JsonElement> Leer(HttpResponseMessage res)
    {
        var texto = await res.Content.ReadAsStringAsync();
        return string.IsNullOrEmpty(texto) ? default : JsonDocument.Parse(texto).RootElement.Clone();
    }

    private async Task<string> Login(string email)
    {
        var (status, json) = await PostJson("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        Assert.Equal(HttpStatusCode.OK, status);
        return json.GetProperty("data").GetProperty("token").GetString()!;
    }

    [Fact]
    public async Task Login_con_hash_de_Laravel_devuelve_token_y_usuario_con_el_formato_de_Laravel()
    {
        var (status, json) = await PostJson("/api/v1/auth/login",
            new { email = BaseDePruebaFixture.EmailActivo, password = BaseDePruebaFixture.Password });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal("Login exitoso", json.GetProperty("message").GetString());

        var data = json.GetProperty("data");
        Assert.Matches(@"^\d+\|[A-Za-z0-9]{48}$", data.GetProperty("token").GetString());

        var user = data.GetProperty("user");
        Assert.Equal(BaseDePruebaFixture.EmailActivo, user.GetProperty("email").GetString());
        Assert.True(user.GetProperty("activo").GetBoolean());
        Assert.False(user.TryGetProperty("password", out _));
        Assert.False(user.TryGetProperty("remember_token", out _));
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{6}Z$", user.GetProperty("created_at").GetString());

        var rol = user.GetProperty("roles")[0];
        Assert.Equal("Personal", rol.GetProperty("name").GetString());
        Assert.Equal(user.GetProperty("id").GetInt64(), rol.GetProperty("pivot").GetProperty("user_id").GetInt64());
        Assert.Equal("mis-inspecciones.view", rol.GetProperty("permissions")[0].GetProperty("name").GetString());

        var personal = user.GetProperty("personal");
        Assert.Equal("Núñez", personal.GetProperty("apellido_paterno").GetString());
        Assert.True(personal.GetProperty("inspector").GetBoolean());
    }

    [Fact]
    public async Task Me_y_user_devuelven_el_usuario_sin_la_ficha_de_personal()
    {
        var token = await Login(BaseDePruebaFixture.EmailActivo);

        foreach (var url in new[] { "/api/v1/auth/me", "/api/v1/user" })
        {
            var (status, json) = await Get(url, token);
            Assert.Equal(HttpStatusCode.OK, status);
            var data = json.GetProperty("data");
            Assert.Equal(BaseDePruebaFixture.EmailActivo, data.GetProperty("email").GetString());
            Assert.False(data.TryGetProperty("personal", out _));
            Assert.Equal("Personal", data.GetProperty("roles")[0].GetProperty("name").GetString());
        }
    }

    [Fact]
    public async Task Password_incorrecta_y_correo_inexistente_dan_la_misma_respuesta()
    {
        var malPassword = await PostJson("/api/v1/auth/login", new { email = BaseDePruebaFixture.EmailActivo, password = "otra" });
        var noExiste = await PostJson("/api/v1/auth/login", new { email = "nadie@prueba.test", password = "otra" });

        Assert.Equal(HttpStatusCode.Unauthorized, malPassword.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, noExiste.Status);
        Assert.Equal("Credenciales incorrectas", malPassword.Json.GetProperty("message").GetString());
        Assert.Equal(malPassword.Json.GetRawText(), noExiste.Json.GetRawText());
    }

    [Fact]
    public async Task Login_sin_datos_responde_422_con_los_errores_por_campo()
    {
        var (status, json) = await PostJson("/api/v1/auth/login", new { email = "no-es-correo" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        var errores = json.GetProperty("errors");
        Assert.True(errores.TryGetProperty("email", out _));
        Assert.True(errores.TryGetProperty("password", out _));
    }

    [Fact]
    public async Task Usuario_inactivo_no_puede_iniciar_sesion()
    {
        var (status, json) = await PostJson("/api/v1/auth/login",
            new { email = BaseDePruebaFixture.EmailInactivo, password = BaseDePruebaFixture.Password });

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("Usuario inactivo. Contacte al administrador.", json.GetProperty("message").GetString());
    }

    /// <summary>Corrige un hallazgo de la auditoría: en Laravel el token seguía funcionando.</summary>
    [Fact]
    public async Task Al_desactivar_un_usuario_su_token_deja_de_funcionar()
    {
        var token = await Login(BaseDePruebaFixture.EmailParaDesactivar);
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/v1/auth/me", token)).Status);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Email == BaseDePruebaFixture.EmailParaDesactivar)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Activo, false));
        }

        try
        {
            var (status, json) = await Get("/api/v1/auth/me", token);
            Assert.Equal(HttpStatusCode.Unauthorized, status);
            Assert.Equal("Unauthenticated.", json.GetProperty("message").GetString());
        }
        finally
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Email == BaseDePruebaFixture.EmailParaDesactivar)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Activo, true));
        }
    }

    [Fact]
    public async Task Logout_revoca_solo_el_token_usado()
    {
        var token1 = await Login(BaseDePruebaFixture.EmailActivo);
        var token2 = await Login(BaseDePruebaFixture.EmailActivo);

        var (status, _) = await PostJson("/api/v1/auth/logout", new { }, token1);
        Assert.Equal(HttpStatusCode.OK, status);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/api/v1/auth/me", token1)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/v1/auth/me", token2)).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer ")]
    [InlineData("Bearer 1|texto-falso")]
    [InlineData("Bearer abc|texto")]
    [InlineData("Bearer texto-sin-id")]
    public async Task Peticiones_sin_token_valido_reciben_401(string? cabecera)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        if (cabecera is not null) req.Headers.TryAddWithoutValidation("Authorization", cabecera);
        var res = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    /// <summary>Un token emitido por Laravel (SHA-256 del texto) sirve también en este backend.</summary>
    [Fact]
    public async Task Acepta_tokens_con_el_formato_de_Laravel_Sanctum()
    {
        const string texto = "TokenDePruebaGeneradoComoLoHariaLaravel1234567890";
        long id;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userId = await db.Users.Where(u => u.Email == BaseDePruebaFixture.EmailActivo).Select(u => u.Id).FirstAsync();
            var pat = new Models.PersonalAccessToken
            {
                TokenableType = @"App\Models\User",
                TokenableId = userId,
                Name = "auth-token",
                Token = TokenService.Hash(texto),
                Abilities = "[\"*\"]",
            };
            db.PersonalAccessTokens.Add(pat);
            await db.SaveChangesAsync();
            id = pat.Id;
        }

        Assert.Equal(HttpStatusCode.OK, (await Get("/api/v1/auth/me", $"{id}|{texto}")).Status);
    }

    [Fact]
    public async Task Check_permission_responde_segun_los_permisos_del_rol()
    {
        var token = await Login(BaseDePruebaFixture.EmailActivo);

        var si = await PostJson("/api/v1/auth/check-permission", new { permission = "mis-inspecciones.view" }, token);
        var no = await PostJson("/api/v1/auth/check-permission", new { permission = "inspecciones.view" }, token);

        Assert.True(si.Json.GetProperty("has_permission").GetBoolean());
        Assert.False(no.Json.GetProperty("has_permission").GetBoolean());
    }

    [Fact]
    public async Task Microsoft_responde_que_aun_no_esta_disponible()
    {
        var (status, _) = await Get("/api/v1/auth/microsoft");
        Assert.Equal(HttpStatusCode.NotImplemented, status);
    }

    [Fact]
    public async Task Cors_permite_el_origen_de_la_app()
    {
        using var req = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/login");
        req.Headers.Add("Origin", "http://localhost:8101");
        req.Headers.Add("Access-Control-Request-Method", "POST");
        req.Headers.Add("Access-Control-Request-Headers", "content-type,authorization");
        var res = await _client.SendAsync(req);

        Assert.Equal("http://localhost:8101", res.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }
}

/// <summary>Usa su propia instancia de la API para que el contador de intentos empiece en cero.</summary>
[Collection("api")]
public class LimiteLoginTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public LimiteLoginTests(ApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task El_sexto_intento_en_un_minuto_recibe_429()
    {
        var cuerpo = new { email = "limite@prueba.test", password = "otra" };
        for (var i = 0; i < 5; i++)
        {
            var res = await _client.PostAsJsonAsync("/api/v1/auth/login", cuerpo);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        var bloqueado = await _client.PostAsJsonAsync("/api/v1/auth/login", cuerpo);
        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueado.StatusCode);
    }
}

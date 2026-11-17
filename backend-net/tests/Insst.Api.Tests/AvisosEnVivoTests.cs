using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Insst.Api.Tests;

/// <summary>Canal de avisos en tiempo real (SignalR): exige sesión, y el token en la URL solo vale ahí.</summary>
[Collection("api")]
public class AvisosEnVivoTests(ApiSinLimiteFactory factory) : IClassFixture<ApiSinLimiteFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<string> Login()
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = BaseDePruebaFixture.EmailActivo, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString()!;
    }

    [Fact]
    public async Task El_canal_exige_sesion_y_el_token_en_la_url_solo_vale_en_el()
    {
        var sinToken = await _client.PostAsync("/hubs/avisos/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Unauthorized, sinToken.StatusCode);

        var token = await Login();
        var conToken = await _client.PostAsync($"/hubs/avisos/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(token)}", null);
        Assert.Equal(HttpStatusCode.OK, conToken.StatusCode);

        var otraRuta = await _client.GetAsync($"/api/v1/auth/me?access_token={Uri.EscapeDataString(token)}");
        Assert.Equal(HttpStatusCode.Unauthorized, otraRuta.StatusCode);
    }
}

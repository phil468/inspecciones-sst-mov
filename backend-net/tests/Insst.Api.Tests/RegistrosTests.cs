using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>Registros (módulo heredado): la app pide la lista justo después de iniciar sesión.</summary>
[Collection("api")]
public class RegistrosTests(ApiSinLimiteFactory factory) : IClassFixture<ApiSinLimiteFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<(HttpStatusCode Status, JsonElement Json)> Enviar(HttpMethod metodo, string url, string token, object? cuerpo = null)
    {
        using var req = new HttpRequestMessage(metodo, "/api/v1/" + url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (cuerpo is not null) req.Content = JsonContent.Create(cuerpo);
        var res = await _client.SendAsync(req);
        var texto = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, texto.Length == 0 ? default : JsonDocument.Parse(texto).RootElement.Clone());
    }

    private async Task<(long Campania, long Fundo)> Catalogos()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var fundo = await db.Fundos.FirstOrDefaultAsync(f => f.Nombre == "Sede de registros");
        if (fundo is null)
        {
            fundo = new Fundo { Nombre = "Sede de registros" };
            db.Fundos.Add(fundo);
            await db.SaveChangesAsync();
        }
        return ((await db.Campanias.FirstAsync()).Id, fundo.Id);
    }

    [Fact]
    public async Task Lista_paginada_solo_con_los_registros_propios()
    {
        var (campania, fundo) = await Catalogos();
        var otro = await Login(BaseDePruebaFixture.EmailOtro);
        Assert.Equal(HttpStatusCode.Created, (await Enviar(HttpMethod.Post, "registros", otro,
            new { campania_id = campania, fundo_id = fundo, cantidad = 3 })).Status);

        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        var (status, json) = await Enviar(HttpMethod.Post, "registros", ana,
            new { campania_id = campania, fundo_id = fundo, cantidad = "12.5", numero_tractor = "T-1", fecha_registro = "2026-03-10T08:00:00" });
        Assert.Equal(HttpStatusCode.Created, status);
        var creado = json.GetProperty("data");
        Assert.Equal("12.50", creado.GetProperty("cantidad").GetString());
        Assert.True(creado.GetProperty("synced").GetBoolean());

        (status, json) = await Enviar(HttpMethod.Get, "registros?page=1&per_page=50", ana);
        Assert.Equal(HttpStatusCode.OK, status);
        var data = json.GetProperty("data");
        Assert.All(data.EnumerateArray(), r => Assert.Equal(creado.GetProperty("user_id").GetInt64(), r.GetProperty("user_id").GetInt64()));
        Assert.Contains(data.EnumerateArray(), r => r.GetProperty("id").GetInt64() == creado.GetProperty("id").GetInt64());
        Assert.Equal(50, json.GetProperty("pagination").GetProperty("per_page").GetInt32());
        Assert.Equal(1, json.GetProperty("pagination").GetProperty("current_page").GetInt32());

        (_, json) = await Enviar(HttpMethod.Get, "registros?fecha_inicio=2026-03-10&fecha_fin=2026-03-10", ana);
        Assert.Contains(json.GetProperty("data").EnumerateArray(), r => r.GetProperty("id").GetInt64() == creado.GetProperty("id").GetInt64());

        (status, json) = await Enviar(HttpMethod.Get, "registros/estadisticas", ana);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(json.GetProperty("data").GetProperty("total").GetInt32() >= 1);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Get, "registros?per_page=0", ana)).Status);
    }

    [Fact]
    public async Task Un_local_id_repetido_devuelve_el_propio_pero_no_el_ajeno()
    {
        var (campania, fundo) = await Catalogos();
        var localId = Guid.NewGuid().ToString();
        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        var cuerpo = new { local_id = localId, campania_id = campania, fundo_id = fundo, cantidad = 1 };

        var (status, json) = await Enviar(HttpMethod.Post, "registros", ana, cuerpo);
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.False(json.GetProperty("data").GetProperty("synced").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Post, "registros", ana, cuerpo)).Status);

        var otro = await Login(BaseDePruebaFixture.EmailOtro);
        Assert.Equal(HttpStatusCode.Conflict, (await Enviar(HttpMethod.Post, "registros", otro, cuerpo)).Status);

        (status, json) = await Enviar(HttpMethod.Post, "registros", ana, new { campania_id = campania, fundo_id = 999999, cantidad = -1 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("fundo_id", out _));
        Assert.True(json.GetProperty("errors").TryGetProperty("cantidad", out _));
    }
}

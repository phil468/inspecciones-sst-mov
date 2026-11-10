using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Insst.Api.Tests;

[Collection("api")]
public class SyncDescargaTests : IClassFixture<ApiSinLimiteFactory>
{
    private readonly HttpClient _client;

    public SyncDescargaTests(ApiSinLimiteFactory factory) => _client = factory.CreateClient();

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        return json.GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<(HttpStatusCode Status, JsonElement Json)> Get(string url, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        return (res.StatusCode, JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone());
    }

    private static List<string> LocalIds(JsonElement json) =>
        json.GetProperty("data").EnumerateArray().Select(i => i.GetProperty("local_id").GetString()!).ToList();

    [Fact]
    public async Task Personal_solo_descarga_las_inspecciones_en_las_que_participa()
    {
        var token = await Login(BaseDePruebaFixture.EmailActivo);
        var (status, json) = await Get("/api/v1/sync/inspecciones?page=1&per_page=250", token);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([BaseDePruebaFixture.LocalIdConAna], LocalIds(json));
        Assert.Equal(1, json.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Administrador_descarga_todas_las_no_borradas_ordenadas_por_fecha()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var (_, json) = await Get("/api/v1/sync/inspecciones", token);

        // Otras pruebas pueden crear más inspecciones: se comprueban solo las de los datos base.
        var base_ = new[] { BaseDePruebaFixture.LocalIdConAna, BaseDePruebaFixture.LocalIdAjena, BaseDePruebaFixture.LocalIdBorrada };
        Assert.Equal([BaseDePruebaFixture.LocalIdConAna, BaseDePruebaFixture.LocalIdAjena],
            LocalIds(json).Where(base_.Contains).ToList());
    }

    /// <summary>En Laravel, un inspector sin cargo desaparecía de la respuesta por un JOIN con cargos.</summary>
    [Fact]
    public async Task Incluye_al_inspector_aunque_no_tenga_cargo_y_ordena_hallazgos_por_riesgo()
    {
        var token = await Login(BaseDePruebaFixture.EmailActivo);
        var (_, json) = await Get("/api/v1/sync/inspecciones", token);
        var inspeccion = json.GetProperty("data")[0];

        var inspector = inspeccion.GetProperty("inspectores")[0];
        Assert.Equal("Núñez", inspector.GetProperty("apellido_paterno").GetString());
        Assert.False(inspector.TryGetProperty("dni", out _));
        Assert.Equal("2026-03-02", inspector.GetProperty("pivot").GetProperty("fecha_firma").GetString());

        var niveles = inspeccion.GetProperty("resultados").EnumerateArray()
            .Select(r => r.GetProperty("nivel_riesgo").GetString()).ToList();
        Assert.Equal(["Alto", "Medio", "Bajo"], niveles);

        Assert.False(inspeccion.TryGetProperty("server_updated_at", out _));
        Assert.Equal(1, inspeccion.GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task Show_respeta_la_misma_visibilidad_que_la_lista()
    {
        var token = await Login(BaseDePruebaFixture.EmailActivo);

        var propia = await Get($"/api/v1/sync/inspecciones/show/{BaseDePruebaFixture.LocalIdConAna}", token);
        var ajena = await Get($"/api/v1/sync/inspecciones/show/{BaseDePruebaFixture.LocalIdAjena}", token);

        Assert.Equal(HttpStatusCode.OK, propia.Status);
        Assert.Equal(HttpStatusCode.NotFound, ajena.Status);
        Assert.Equal("Inspección no encontrada", ajena.Json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Las_borradas_llegan_como_tombstones()
    {
        var token = await Login(BaseDePruebaFixture.EmailActivo);

        var (_, descarga) = await Get("/api/v1/sync/inspecciones", token);
        var (_, deleted) = await Get("/api/v1/sync/inspecciones/deleted", token);

        foreach (var lista in new[] { descarga.GetProperty("deleted"), deleted.GetProperty("data") })
        {
            var tombstone = Assert.Single(lista.EnumerateArray());
            Assert.Equal(BaseDePruebaFixture.LocalIdBorrada, tombstone.GetProperty("local_id").GetString());
        }
    }

    [Fact]
    public async Task Con_ultima_sincronizacion_futura_no_descarga_nada()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var (_, json) = await Get("/api/v1/sync/inspecciones?ultima_sincronizacion=2099-01-01T00:00:00Z", token);

        Assert.Empty(json.GetProperty("data").EnumerateArray());
        Assert.Empty(json.GetProperty("deleted").EnumerateArray());
    }

    [Fact]
    public async Task Pagina_los_resultados()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var (_, todas) = await Get("/api/v1/sync/inspecciones", token);
        var (_, json) = await Get("/api/v1/sync/inspecciones?page=2&per_page=1", token);

        var total = todas.GetProperty("total").GetInt32();
        Assert.True(total >= 2);
        Assert.Equal([LocalIds(todas)[1]], LocalIds(json));
        var paginacion = json.GetProperty("pagination");
        Assert.Equal(total, paginacion.GetProperty("total").GetInt32());
        Assert.Equal(total, paginacion.GetProperty("last_page").GetInt32());
        Assert.Equal(2, paginacion.GetProperty("current_page").GetInt32());
    }

    [Theory]
    [InlineData("per_page=0")]
    [InlineData("per_page=501")]
    [InlineData("page=abc")]
    [InlineData("ultima_sincronizacion=no-es-fecha")]
    public async Task Parametros_invalidos_responden_422(string query)
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var (status, json) = await Get($"/api/v1/sync/inspecciones?{query}", token);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.False(json.GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task Catalogos_solo_envia_los_que_cambiaron()
    {
        var token = await Login(BaseDePruebaFixture.EmailActivo);

        var (_, primera) = await Get("/api/v1/sync/catalogos", token);
        var versiones = primera.GetProperty("versiones");
        Assert.Equal(9, versiones.EnumerateObject().Count());
        Assert.Equal("Campaña 2026", primera.GetProperty("data").GetProperty("campanias")[0].GetProperty("nombre").GetString());

        // Con todas las versiones al día no llega ningún catálogo; con una vieja, solo ese.
        var query = string.Join('&', versiones.EnumerateObject()
            .Select(v => $"versiones%5B{v.Name}%5D={(v.Name == "fundos" ? "vieja" : v.Value.GetString())}"));
        var (_, segunda) = await Get($"/api/v1/sync/catalogos?{query}", token);

        Assert.Equal(["fundos"], segunda.GetProperty("data").EnumerateObject().Select(p => p.Name).ToList());
    }

    [Theory]
    [InlineData("/api/v1/sync/catalogos")]
    [InlineData("/api/v1/sync/inspecciones")]
    [InlineData("/api/v1/sync/inspecciones/deleted")]
    [InlineData("/api/v1/sync/registros")]
    [InlineData("/api/v1/sync/status")]
    public async Task Sin_token_responde_401(string url)
    {
        var res = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }
}

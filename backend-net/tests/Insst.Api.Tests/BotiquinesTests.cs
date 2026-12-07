using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>
/// Catálogo de botiquines (SIG-FR-055). Bruno tiene los permisos botiquines.* que crea la
/// migración; Ana (rol Personal) no tiene ninguno. Cada prueba usa códigos propios.
/// </summary>
[Collection("api")]
public class BotiquinesTests : IClassFixture<ApiSinLimiteFactory>
{
    private const string EmailBruno = "bruno.botiquin@prueba.test";
    private readonly HttpClient _client;
    private readonly long _sedeId;

    public BotiquinesTests(ApiSinLimiteFactory factory)
    {
        _client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sede = db.Fundos.FirstOrDefault(f => f.Nombre == "SEDE BOTIQUINES");
        if (sede is null)
        {
            sede = new Fundo { Nombre = "SEDE BOTIQUINES" };
            db.Fundos.Add(sede);
        }
        if (!db.Users.Any(u => u.Email == EmailBruno))
        {
            var permisos = db.Permissions.Where(p => p.Name.StartsWith("botiquines.")).ToList();
            var rol = new Role { Name = "Botiquines", RolePermissions = permisos.Select(p => new RolePermission { Permission = p }).ToList() };
            db.Users.Add(new User
            {
                Name = "Bruno", Email = EmailBruno, Password = BaseDePruebaFixture.HashLaravel,
                UserRoles = [new UserRole { Role = rol }],
            });
        }
        db.SaveChanges();
        _sedeId = sede.Id;
    }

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

    private async Task<HttpResponseMessage> Descargar(string url, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/" + url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    [Fact]
    public async Task Sin_permisos_de_botiquines_no_se_ve_el_catalogo()
    {
        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        var (status, json) = await Enviar(HttpMethod.Get, "botiquines", ana);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Contains("botiquines.view", json.GetProperty("required_permission").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Post, "botiquines", ana, new { codigo = "X", tipo = "fijo" })).Status);
    }

    [Fact]
    public async Task La_migracion_carga_los_insumos_del_estandar_y_el_inventario()
    {
        var bruno = await Login(EmailBruno);
        var (_, portatil) = await Enviar(HttpMethod.Get, "botiquin-insumos?tipo=portatil", bruno);
        var insumos = portatil.GetProperty("data").EnumerateArray().ToList();
        Assert.Equal(10, insumos.Count(i => i.GetProperty("activo").GetBoolean()));
        var bandas = insumos.Single(i => i.GetProperty("nombre").GetString() == "Bandas adhesivas");
        Assert.Equal(20, bandas.GetProperty("minimo").GetInt32());
        Assert.False(insumos.Single(i => i.GetProperty("nombre").GetString() == "Tijera punta roma")
            .GetProperty("controla_vencimiento").GetBoolean());

        var (_, fijo) = await Enviar(HttpMethod.Get, "botiquin-insumos?tipo=fijo", bruno);
        Assert.True(fijo.GetProperty("data").GetArrayLength() >= 17);

        var (_, lista) = await Enviar(HttpMethod.Get, "botiquines?tipo=portatil", bruno);
        var movil = lista.GetProperty("data").EnumerateArray().Single(b => b.GetProperty("codigo").GetString() == "BTMV2601");
        Assert.Equal("ANQ-880", movil.GetProperty("placa").GetString());
        Assert.EndsWith("/botiquin/BTMV2601", movil.GetProperty("url_qr").GetString());
        Assert.Equal(JsonValueKind.Null, movil.GetProperty("ultima_inspeccion").ValueKind);
    }

    [Fact]
    public async Task Fijo_pide_sede_portatil_pide_placa_y_el_codigo_es_unico()
    {
        var bruno = await Login(EmailBruno);

        var (s1, j1) = await Enviar(HttpMethod.Post, "botiquines", bruno, new { codigo = "T-FIJO-1", tipo = "fijo" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, s1);
        Assert.True(j1.GetProperty("errors").TryGetProperty("fundo_id", out _));

        var (s2, j2) = await Enviar(HttpMethod.Post, "botiquines", bruno, new { codigo = "T-MOVIL-1", tipo = "portatil" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, s2);
        Assert.True(j2.GetProperty("errors").TryGetProperty("placa", out _));

        var (s3, j3) = await Enviar(HttpMethod.Post, "botiquines", bruno, new { codigo = "otro", tipo = "mochila" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, s3);
        Assert.True(j3.GetProperty("errors").TryGetProperty("tipo", out _));

        var (creado, json) = await Enviar(HttpMethod.Post, "botiquines", bruno,
            new { codigo = " t-fijo-1 ", tipo = "fijo", fundo_id = _sedeId, ubicacion = "Garita" });
        Assert.Equal(HttpStatusCode.Created, creado);
        var data = json.GetProperty("data");
        Assert.Equal("T-FIJO-1", data.GetProperty("codigo").GetString());
        Assert.Equal("SEDE BOTIQUINES · Garita", data.GetProperty("descripcion").GetString());
        var id = data.GetProperty("id").GetInt64();

        var (dup, jdup) = await Enviar(HttpMethod.Post, "botiquines", bruno,
            new { codigo = "T-FIJO-1", tipo = "fijo", fundo_id = _sedeId });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, dup);
        Assert.True(jdup.GetProperty("errors").TryGetProperty("codigo", out _));

        // El QR trae el código: la búsqueda no distingue mayúsculas.
        var (encontrado, porCodigo) = await Enviar(HttpMethod.Get, "botiquines/codigo/t-fijo-1", bruno);
        Assert.Equal(HttpStatusCode.OK, encontrado);
        Assert.Equal(id, porCodigo.GetProperty("data").GetProperty("id").GetInt64());

        // Editar solo lo enviado; luego borrar libera el código.
        var (editado, jEdit) = await Enviar(HttpMethod.Put, $"botiquines/{id}", bruno, new { ubicacion = "Almacén" });
        Assert.Equal(HttpStatusCode.OK, editado);
        Assert.Equal("Almacén", jEdit.GetProperty("data").GetProperty("ubicacion").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"botiquines/{id}", bruno)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(HttpMethod.Get, "botiquines/codigo/T-FIJO-1", bruno)).Status);
        var (otraVez, _) = await Enviar(HttpMethod.Post, "botiquines", bruno,
            new { codigo = "T-FIJO-1", tipo = "fijo", fundo_id = _sedeId });
        Assert.Equal(HttpStatusCode.Created, otraVez);
    }

    [Fact]
    public async Task El_QR_se_descarga_en_PNG_y_la_hoja_para_imprimir_en_Excel()
    {
        var bruno = await Login(EmailBruno);
        var (_, json) = await Enviar(HttpMethod.Post, "botiquines", bruno,
            new { codigo = "T-QR-1", tipo = "portatil", placa = "abc-123", tipo_vehiculo = "Camioneta" });
        var id = json.GetProperty("data").GetProperty("id").GetInt64();
        Assert.Equal("ABC-123", json.GetProperty("data").GetProperty("placa").GetString());

        using var png = await Descargar($"botiquines/{id}/qr", bruno);
        Assert.Equal(HttpStatusCode.OK, png.StatusCode);
        Assert.Equal("image/png", png.Content.Headers.ContentType?.MediaType);
        var bytes = await png.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes[..4]);

        using var hoja = await Descargar($"botiquines/qr-imprimible?ids={id}", bruno);
        Assert.Equal(HttpStatusCode.OK, hoja.StatusCode);
        var xlsx = await hoja.Content.ReadAsByteArrayAsync();
        Assert.Equal((byte)'P', xlsx[0]);
        Assert.Equal((byte)'K', xlsx[1]);
        using var libro = new ClosedXML.Excel.XLWorkbook(new MemoryStream(xlsx));
        var celdas = libro.Worksheet(1).CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Contains("T-QR-1", celdas);
        Assert.Single(libro.Worksheet(1).Pictures);
    }

    [Fact]
    public async Task Un_insumo_nuevo_va_al_final_de_su_tipo_y_valida_el_minimo()
    {
        var bruno = await Login(EmailBruno);
        var (malo, jMalo) = await Enviar(HttpMethod.Post, "botiquin-insumos", bruno,
            new { tipo = "portatil", nombre = "Agua oxigenada", minimo = -1, unidad = "und." });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, malo);
        Assert.True(jMalo.GetProperty("errors").TryGetProperty("minimo", out _));

        var (_, antes) = await Enviar(HttpMethod.Get, "botiquin-insumos?tipo=portatil", bruno);
        var maxOrden = antes.GetProperty("data").EnumerateArray().Max(i => i.GetProperty("orden").GetInt32());

        var (creado, json) = await Enviar(HttpMethod.Post, "botiquin-insumos", bruno,
            new { tipo = "portatil", nombre = "Agua oxigenada", minimo = 1, unidad = "und.", presentacion = "120 ml" });
        Assert.Equal(HttpStatusCode.Created, creado);
        var data = json.GetProperty("data");
        Assert.Equal(maxOrden + 1, data.GetProperty("orden").GetInt32());
        Assert.True(data.GetProperty("controla_vencimiento").GetBoolean());

        var id = data.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"botiquin-insumos/{id}", bruno)).Status);
        var (_, despues) = await Enviar(HttpMethod.Get, "botiquin-insumos?tipo=portatil", bruno);
        Assert.DoesNotContain(despues.GetProperty("data").EnumerateArray(), i => i.GetProperty("id").GetInt64() == id);
    }
}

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

    // ------------------------------------------------------------ inspección mensual

    private static readonly string FotoPng =
        "data:image/png;base64," + Convert.ToBase64String(Insst.Api.Services.EtiquetasQr.Png("foto de prueba", 4));

    private async Task<(long Id, List<JsonElement> Insumos)> BotiquinPortatil(string token, string codigo)
    {
        var (_, json) = await Enviar(HttpMethod.Post, "botiquines", token,
            new { codigo, tipo = "portatil", placa = codigo + "-P" });
        var id = json.GetProperty("data").GetProperty("id").GetInt64();
        var (_, ins) = await Enviar(HttpMethod.Get, "botiquin-insumos?tipo=portatil&solo_activos=1", token);
        return (id, ins.GetProperty("data").EnumerateArray().ToList());
    }

    private static object[] ItemsCompletos(List<JsonElement> insumos, Func<JsonElement, (int Cantidad, string? Vence)>? cambio = null)
    {
        var vence = DateTime.UtcNow.AddYears(1).ToString("yyyy-MM-dd");
        return insumos.Select(i =>
        {
            var minimo = i.GetProperty("minimo").GetInt32();
            var controla = i.GetProperty("controla_vencimiento").GetBoolean();
            var (cantidad, fecha) = cambio?.Invoke(i) ?? (minimo, controla ? vence : null);
            return (object)new { insumo_id = i.GetProperty("id").GetInt64(), cantidad, fecha_vencimiento = fecha };
        }).ToArray();
    }

    [Fact]
    public async Task Inspeccion_completa_es_conforme_una_por_mes_y_el_reintento_no_duplica()
    {
        var bruno = await Login(EmailBruno);
        var (id, insumos) = await BotiquinPortatil(bruno, "T-INSP-1");
        var localId = Guid.NewGuid().ToString();
        var cuerpo = new { local_id = localId, botiquin_id = id, items = ItemsCompletos(insumos), foto = FotoPng, observaciones = "Todo en orden" };

        var (creada, json) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", bruno, cuerpo);
        Assert.Equal(HttpStatusCode.Created, creada);
        var data = json.GetProperty("data");
        Assert.True(data.GetProperty("conforme").GetBoolean());
        Assert.Equal("Bruno", data.GetProperty("inspeccionado_por").GetString());
        var inspeccionId = data.GetProperty("id").GetInt64();

        // El mismo envío otra vez (reintento) devuelve lo guardado.
        var (reintento, jr) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", bruno, cuerpo);
        Assert.Equal(HttpStatusCode.OK, reintento);
        Assert.Equal(inspeccionId, jr.GetProperty("data").GetProperty("resumen").GetProperty("id").GetInt64());

        // Otra inspección del mismo botiquín en el mes: conflicto.
        var (otra, jo) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", bruno,
            new { local_id = Guid.NewGuid().ToString(), botiquin_id = id, items = ItemsCompletos(insumos), foto = FotoPng });
        Assert.Equal(HttpStatusCode.Conflict, otra);
        Assert.Equal(inspeccionId, jo.GetProperty("data").GetProperty("id").GetInt64());

        // La lista de botiquines muestra la última inspección y la foto se puede ver.
        var (_, ficha) = await Enviar(HttpMethod.Get, $"botiquines/{id}", bruno);
        Assert.True(ficha.GetProperty("data").GetProperty("ultima_inspeccion").GetProperty("conforme").GetBoolean());
        using var foto = await Descargar($"botiquin-inspecciones/{inspeccionId}/foto", bruno);
        Assert.Equal(HttpStatusCode.OK, foto.StatusCode);
        Assert.Equal("image/png", foto.Content.Headers.ContentType?.MediaType);

        var (_, mes) = await Enviar(HttpMethod.Get, "botiquin-inspecciones", bruno);
        Assert.Contains(mes.GetProperty("data").EnumerateArray(), i => i.GetProperty("id").GetInt64() == inspeccionId);
        var (_, detalle) = await Enviar(HttpMethod.Get, $"botiquin-inspecciones/{inspeccionId}", bruno);
        Assert.Equal(insumos.Count, detalle.GetProperty("data").GetProperty("items").GetArrayLength());
        Assert.All(detalle.GetProperty("data").GetProperty("items").EnumerateArray(),
            i => Assert.True(i.GetProperty("fecha_vencimiento").GetString() is null or { Length: 10 }));
    }

    [Fact]
    public async Task Un_insumo_vencido_o_bajo_el_minimo_hace_no_conforme()
    {
        var bruno = await Login(EmailBruno);
        var (id1, insumos) = await BotiquinPortatil(bruno, "T-INSP-2");
        var vencido = DateTime.UtcNow.AddDays(-10).ToString("yyyy-MM-dd");
        var alcoholId = insumos.First(i => i.GetProperty("nombre").GetString() == "Alcohol").GetProperty("id").GetInt64();
        var items = ItemsCompletos(insumos, i => i.GetProperty("id").GetInt64() == alcoholId
            ? (5, vencido)
            : (i.GetProperty("minimo").GetInt32(), i.GetProperty("controla_vencimiento").GetBoolean() ? DateTime.UtcNow.AddYears(1).ToString("yyyy-MM-dd") : null));
        var (s1, j1) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", bruno,
            new { local_id = Guid.NewGuid().ToString(), botiquin_id = id1, items, foto = FotoPng });
        Assert.Equal(HttpStatusCode.Created, s1);
        Assert.False(j1.GetProperty("data").GetProperty("conforme").GetBoolean());
        Assert.Equal(1, j1.GetProperty("data").GetProperty("vencidos").GetInt32());
        Assert.Equal(0, j1.GetProperty("data").GetProperty("faltantes").GetInt32());

        var (id2, _) = await BotiquinPortatil(bruno, "T-INSP-3");
        var gasasId = insumos.First(i => i.GetProperty("nombre").GetString() == "Gasas esterilizadas").GetProperty("id").GetInt64();
        var items2 = ItemsCompletos(insumos, i => i.GetProperty("id").GetInt64() == gasasId
            ? (3, DateTime.UtcNow.AddYears(1).ToString("yyyy-MM-dd"))
            : (i.GetProperty("minimo").GetInt32(), i.GetProperty("controla_vencimiento").GetBoolean() ? DateTime.UtcNow.AddYears(1).ToString("yyyy-MM-dd") : null));
        var (s2, j2) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", bruno,
            new { local_id = Guid.NewGuid().ToString(), botiquin_id = id2, items = items2, foto = FotoPng });
        Assert.Equal(HttpStatusCode.Created, s2);
        Assert.False(j2.GetProperty("data").GetProperty("conforme").GetBoolean());
        Assert.Equal(1, j2.GetProperty("data").GetProperty("faltantes").GetInt32());
    }

    [Fact]
    public async Task La_inspeccion_pide_todos_los_insumos_la_foto_y_los_vencimientos()
    {
        var bruno = await Login(EmailBruno);
        var (id, insumos) = await BotiquinPortatil(bruno, "T-INSP-4");

        var (sinFoto, jf) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", bruno,
            new { local_id = Guid.NewGuid().ToString(), botiquin_id = id, items = ItemsCompletos(insumos) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sinFoto);
        Assert.True(jf.GetProperty("errors").TryGetProperty("foto", out _));

        var (incompleta, ji) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", bruno,
            new { local_id = Guid.NewGuid().ToString(), botiquin_id = id, items = ItemsCompletos(insumos).Skip(1).ToArray(), foto = FotoPng });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, incompleta);
        Assert.Contains(ji.GetProperty("errors").EnumerateObject(), p => p.Name.StartsWith("items."));

        var sinFecha = ItemsCompletos(insumos, i => (i.GetProperty("minimo").GetInt32(), null));
        var (s3, j3) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", bruno,
            new { local_id = Guid.NewGuid().ToString(), botiquin_id = id, items = sinFecha, foto = FotoPng });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, s3);
        Assert.Contains(j3.GetProperty("errors").EnumerateObject(), p => p.Name.EndsWith("fecha_vencimiento"));

        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        var (prohibido, _) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", ana,
            new { local_id = Guid.NewGuid().ToString(), botiquin_id = id, items = ItemsCompletos(insumos), foto = FotoPng });
        Assert.Equal(HttpStatusCode.Forbidden, prohibido);
    }

    [Fact]
    public async Task El_excel_SIG_FR_055_sale_lleno_por_botiquin_y_por_tipo()
    {
        var bruno = await Login(EmailBruno);
        var (id, insumos) = await BotiquinPortatil(bruno, "T-XLS-1");
        var gasas = insumos.FindIndex(i => i.GetProperty("nombre").GetString() == "Gasas esterilizadas");
        var items = ItemsCompletos(insumos, i => i.GetProperty("nombre").GetString() == "Gasas esterilizadas"
            ? (3, "2030-05-31")
            : (i.GetProperty("minimo").GetInt32(), i.GetProperty("controla_vencimiento").GetBoolean() ? "2030-01-15" : null));
        var (creada, _) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", bruno, new
        {
            local_id = Guid.NewGuid().ToString(), botiquin_id = id, items, foto = FotoPng, firma = FotoPng, observaciones = "=1+1",
        });
        Assert.Equal(HttpStatusCode.Created, creada);

        using var res = await Descargar($"botiquin-inspecciones/excel?botiquinId={id}", bruno);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.StartsWith("SIG-FR-055_T-XLS-1_", res.Content.Headers.ContentDisposition?.FileNameStar);
        var bytes = await res.Content.ReadAsByteArrayAsync();
        Guardar("botiquin.xlsx", bytes);
        using var libro = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
        Assert.Equal(["T-XLS-1 ENE-JUN", "T-XLS-1 JUL-DIC", "INSUMOS", "INVENTARIO"], libro.Worksheets.Select(w => w.Name));

        var mes = Insst.Api.Services.EstadosHallazgo.HoyLima().Month;
        var hoja = libro.Worksheet(mes <= 6 ? 1 : 2);
        var fila = 11 + 4 * ((mes - 1) % 6);
        Assert.Equal("T-XLS-1", hoja.Cell("H6").GetString());
        Assert.Equal("X", hoja.Cell("G6").GetString());
        Assert.Equal("ALCOHOL", hoja.Cell("D9").GetString());
        Assert.Equal(3, hoja.Cell(fila, 4 + gasas).GetValue<int>());
        Assert.Equal("31/05/2030", hoja.Cell(fila + 1, 4 + gasas).GetString());
        Assert.Equal("Bruno", hoja.Cell(fila + 2, 4).GetString());
        Assert.Contains(hoja.Column(mes <= 6 ? 15 : 16).CellsUsed(), c => c.GetString() == "NO\n=1+1" && !c.HasFormula);
        Assert.Equal(2, hoja.Pictures.Count); // logo y firma
        // El logo conserva el recorte de la plantilla en las dos hojas.
        using (var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(new MemoryStream(bytes), false))
            Assert.Equal(2, doc.WorkbookPart!.WorksheetParts.Where(w => w.DrawingsPart is not null)
                .Sum(w => w.DrawingsPart!.WorksheetDrawing!.Descendants<DocumentFormat.OpenXml.Drawing.SourceRectangle>().Count(r => r.Left != null)));

        using var fijos = await Descargar("botiquin-inspecciones/excel?tipo=fijo&anio=2026&semestre=2", bruno);
        Assert.Equal(HttpStatusCode.OK, fijos.StatusCode);
        Guardar("fijos.xlsx", await fijos.Content.ReadAsByteArrayAsync());
        using var ana = await Descargar("botiquin-inspecciones/excel?tipo=fijo", await Login(BaseDePruebaFixture.EmailActivo));
        Assert.Equal(HttpStatusCode.Forbidden, ana.StatusCode);
    }

    [Fact]
    public async Task El_excel_agrega_columnas_si_hay_mas_insumos_que_en_el_formato()
    {
        var bruno = await Login(EmailBruno);
        var nuevos = new List<long>();
        foreach (var nombre in new[] { "Extra uno", "Extra dos" })
        {
            var (_, j) = await Enviar(HttpMethod.Post, "botiquin-insumos", bruno, new { tipo = "portatil", nombre, minimo = 1, unidad = "und." });
            nuevos.Add(j.GetProperty("data").GetProperty("id").GetInt64());
        }
        try
        {
            using var res = await Descargar("botiquin-inspecciones/excel?tipo=portatil&semestre=2", bruno);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var bytes = await res.Content.ReadAsByteArrayAsync();
            Guardar("columnas.xlsx", bytes);
            using var libro = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
            var titulos = libro.Worksheet(1).Row(9).CellsUsed().Select(c => c.GetString()).ToList();
            Assert.Contains("EXTRA UNO", titulos);
            Assert.Contains("EXTRA DOS", titulos);
            Assert.StartsWith("¿ES CONFORME?", titulos[^1]);
        }
        finally
        {
            foreach (var id in nuevos) await Enviar(HttpMethod.Delete, $"botiquin-insumos/{id}", bruno);
        }
    }

    /// <summary>Para revisar a ojo el resultado: INSST_GUARDAR_EXCEL=carpeta.</summary>
    private static void Guardar(string nombre, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("INSST_GUARDAR_EXCEL") is { Length: > 0 } carpeta)
            File.WriteAllBytes(Path.Combine(carpeta, nombre), bytes);
    }
}

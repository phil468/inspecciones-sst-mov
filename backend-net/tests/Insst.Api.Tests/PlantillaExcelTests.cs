using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>Formato Excel de una inspección. Las inspecciones son del administrador; Ana no participa en ellas.</summary>
[Collection("api")]
public class PlantillaExcelTests(ApiSinLimiteFactory factory) : IClassFixture<ApiSinLimiteFactory>
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private readonly HttpClient _client = factory.CreateClient();

    private async Task<string> CrearAsync(int hallazgos, int inspectores, string descripcion = "Cable expuesto")
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var admin = await db.Users.SingleAsync(u => u.Email == BaseDePruebaFixture.EmailAdmin);
        var empresa = await db.Empresas.FirstAsync();
        empresa.Domicilio = "Av. Principal 123";
        empresa.ActividadEconomica = "Minería";
        var cargo = new Cargo { Name = "Supervisor SST" };

        var ruta = $"inspecciones/fotos_iniciales/plantilla_{Guid.NewGuid():N}.png";
        var absoluta = Path.Combine(ApiFactory.CarpetaFotos, ruta);
        Directory.CreateDirectory(Path.GetDirectoryName(absoluta)!);
        await File.WriteAllBytesAsync(absoluta, Png);

        var inspeccion = new Inspeccion
        {
            LocalId = Guid.NewGuid().ToString(), UserId = admin.Id, EmpresaId = empresa.Id, NumeroRegistro = "2026/X",
            TipoInspeccion = "No Planeada", FechaHoraInspeccion = new DateTime(2026, 11, 7, 15, 52, 0),
            Objetivo = "Verificar", DescripcionCausa = "Causa", ConclusionesRecomendaciones = "Conclusión",
            Version = 1, ServerUpdatedAt = DateTime.UtcNow,
            Inspectores = Enumerable.Range(1, inspectores).Select(k => new InspeccionInspector
            {
                LocalId = Guid.NewGuid().ToString(), FechaFirma = new DateOnly(2026, 11, k),
                FirmaDigital = k == 1 ? "data:image/png;base64," + Convert.ToBase64String(Png) : null,
                Personal = new Personal
                {
                    Nombres = $"Insp{k}", ApellidoPaterno = "Paterno", ApellidoMaterno = "Materno", EmpresaId = empresa.Id,
                    Cargo = k == 1 ? cargo : null,
                },
            }).ToList(),
            Resultados = Enumerable.Range(1, hallazgos).Select(k => new ResultadoInspeccion
            {
                LocalId = Guid.NewGuid().ToString(), Descripcion = $"{descripcion} {k}", NivelRiesgo = "Alto",
                AccionTomar = "Aislar", RegistroFotograficoInicial = ruta,
            }).ToList(),
        };
        db.Inspecciones.Add(inspeccion);
        await db.SaveChangesAsync();
        return inspeccion.LocalId!;
    }

    private async Task<HttpResponseMessage> Descargar(string localId, string email)
    {
        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString();
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/inspecciones/{localId}/template");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    private static async Task<IXLWorksheet> Hoja(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", res.Content.Headers.ContentType!.MediaType);
        var libro = new XLWorkbook(new MemoryStream(await res.Content.ReadAsByteArrayAsync()));
        return libro.Worksheets.FirstOrDefault(w => w.TabActive) ?? libro.Worksheet(1);
    }

    [Fact]
    public async Task Llena_la_plantilla_con_hallazgos_firmas_y_fotos()
    {
        var localId = await CrearAsync(hallazgos: 2, inspectores: 2);
        var res = await Descargar(localId, BaseDePruebaFixture.EmailAdmin);
        Assert.Equal("inspeccion_2026_X.xlsx", res.Content.Headers.ContentDisposition!.FileName);
        var hoja = await Hoja(res);

        Assert.Equal("2026/X", hoja.Cell("B8").GetString());
        Assert.Equal("Av. Principal 123", hoja.Cell("F12").GetString());
        Assert.Equal("Minería", hoja.Cell("I12").GetString());
        Assert.Equal("07/11/2026", hoja.Cell("D14").GetString());
        Assert.Equal("03:52 PM", hoja.Cell("A17").GetString());
        Assert.Equal("X", hoja.Cell("F17").GetString());
        Assert.Equal(["Paterno Materno Insp1", "Paterno Materno Insp2"], hoja.Cell("J14").GetString().Split(", ").Order());

        // Hallazgos desde la fila 23; lo de abajo sube 3 filas (2 hallazgos - 5 filas vacías).
        Assert.Equal("Cable expuesto 1", hoja.Cell("A23").GetString());
        Assert.Equal("Cable expuesto 2", hoja.Cell("A24").GetString());
        Assert.Equal("Alto", hoja.Cell("E23").GetString());
        Assert.True(hoja.Cell("A23").IsMerged());
        Assert.Equal("Causa", hoja.Cell("A26").GetString());
        Assert.Equal("Conclusión", hoja.Cell("A29").GetString());

        // Una fila por inspector desde la 34. Un inspector sin cargo también firma (Laravel lo omitía).
        var firmas = new[] { 34, 35 }.ToDictionary(f => hoja.Cell($"A{f}").GetString(), f => f);
        var f1 = firmas["Nombre: Paterno Materno, Insp1"];
        var f2 = firmas["Nombre: Paterno Materno, Insp2"];
        Assert.Equal("Cargo: Supervisor SST", hoja.Cell($"E{f1}").GetString());
        Assert.Equal("Fecha: 01/11/2026", hoja.Cell($"H{f1}").GetString());
        Assert.Equal("Cargo: ", hoja.Cell($"E{f2}").GetString());
        Assert.Equal("Fecha: 02/11/2026", hoja.Cell($"H{f2}").GetString());
        Assert.Equal("$A$1:$K$35", hoja.PageSetup.PrintAreas.Single().RangeAddress.ToString());

        var fotos = hoja.Pictures.Select(p => p.TopLeftCell.Address.ToString()).ToList();
        Assert.Contains("C23", fotos);
        Assert.Contains("C24", fotos);
        Assert.Contains($"K{f1}", fotos);
    }

    [Fact]
    public async Task Un_texto_que_empieza_con_igual_nunca_se_vuelve_formula()
    {
        var localId = await CrearAsync(hallazgos: 1, inspectores: 1, descripcion: "=HYPERLINK(\"http://atacante.test\",\"clic\")");
        var hoja = await Hoja(await Descargar(localId, BaseDePruebaFixture.EmailAdmin));

        var celda = hoja.Cell("A23");
        Assert.False(celda.HasFormula);
        Assert.Equal(XLDataType.Text, celda.DataType);
        Assert.StartsWith("=HYPERLINK", celda.GetString());
    }

    [Fact]
    public async Task Sin_hallazgos_las_firmas_quedan_en_la_fila_37()
    {
        var localId = await CrearAsync(hallazgos: 0, inspectores: 1);
        var hoja = await Hoja(await Descargar(localId, BaseDePruebaFixture.EmailAdmin));
        Assert.Equal("Causa", hoja.Cell("A29").GetString());
        Assert.Equal("Nombre: Paterno Materno, Insp1", hoja.Cell("A37").GetString());
    }

    [Fact]
    public async Task Quien_no_ve_la_inspeccion_recibe_404()
    {
        var localId = await CrearAsync(hallazgos: 1, inspectores: 1);
        Assert.Equal(HttpStatusCode.NotFound, (await Descargar(localId, BaseDePruebaFixture.EmailActivo)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Descargar(Guid.NewGuid().ToString(), BaseDePruebaFixture.EmailAdmin)).StatusCode);
    }
}

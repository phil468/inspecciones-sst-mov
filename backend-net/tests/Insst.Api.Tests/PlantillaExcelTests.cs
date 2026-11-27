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

/// <summary>
/// Formato SIG-FR-056 de una inspección. Las inspecciones son del administrador; Ana no participa en ellas.
/// </summary>
[Collection("api")]
public class PlantillaExcelTests(ApiSinLimiteFactory factory) : IClassFixture<ApiSinLimiteFactory>
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private readonly HttpClient _client = factory.CreateClient();

    private async Task<string> CrearAsync(int hallazgos, int inspectores, string descripcion = "Cable expuesto",
        string tipo = "No Planeada")
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var admin = await db.Users.SingleAsync(u => u.Email == BaseDePruebaFixture.EmailAdmin);
        var empresa = await db.Empresas.FirstAsync();
        empresa.Domicilio = "Av. Principal 123";
        empresa.ActividadEconomica = "Minería";
        var cargo = new Cargo { Name = "Supervisor SST" };
        var sede = new Fundo { Nombre = "Chilca", NumeroTrabajadores = 85 };
        var patio = new Area { Name = "Patio de maniobras", EmpresaId = empresa.Id };
        var almacen = new Area { Name = "Almacén", EmpresaId = empresa.Id };
        db.AddRange(sede, patio, almacen);
        await db.SaveChangesAsync();
        // Guardados antes, para que los hallazgos se creen en orden.
        var responsables = new[]
        {
            new Personal { Nombres = "Resp1", ApellidoPaterno = "Soto", EmpresaId = empresa.Id, Cargo = cargo },
            new Personal { Nombres = "Resp2", ApellidoPaterno = "Soto", EmpresaId = empresa.Id, AreaId = patio.Id },
        };
        db.Personal.AddRange(responsables);
        await db.SaveChangesAsync();

        var ruta = $"inspecciones/fotos_iniciales/plantilla_{Guid.NewGuid():N}.png";
        var absoluta = Path.Combine(ApiFactory.CarpetaFotos, ruta);
        Directory.CreateDirectory(Path.GetDirectoryName(absoluta)!);
        await File.WriteAllBytesAsync(absoluta, Png);

        var inspeccion = new Inspeccion
        {
            LocalId = Guid.NewGuid().ToString(), UserId = admin.Id, EmpresaId = empresa.Id, NumeroRegistro = "2026/X",
            FundoId = sede.Id, TipoInspeccion = tipo, FechaHoraInspeccion = new DateTime(2026, 11, 7, 15, 52, 0),
            Objetivo = "Verificar", DescripcionCausa = "Causa", ConclusionesRecomendaciones = "Conclusión",
            Version = 1, ServerUpdatedAt = DateTime.UtcNow,
            Areas = [new InspeccionArea { LocalId = Guid.NewGuid().ToString(), AreaId = almacen.Id }],
            Inspectores = Enumerable.Range(1, inspectores).Select(k => new InspeccionInspector
            {
                LocalId = Guid.NewGuid().ToString(), FechaFirma = new DateOnly(2026, 11, k),
                FirmaDigital = k == 1 ? "data:image/png;base64," + Convert.ToBase64String(Png) : null,
                Personal = new Personal
                {
                    Nombres = $"Insp{k}", ApellidoPaterno = "Paterno", ApellidoMaterno = "Materno", EmpresaId = empresa.Id,
                },
            }).ToList(),
            Resultados = Enumerable.Range(1, hallazgos).Select(k => new ResultadoInspeccion
            {
                LocalId = Guid.NewGuid().ToString(), Descripcion = $"{descripcion} {k}", NivelRiesgo = k == 1 ? "Alto" : "Bajo",
                AccionTomar = "Aislar", RegistroFotograficoInicial = ruta, FechaLimite = new DateOnly(2026, 11, 9),
                // El primero con área propia; los demás, como los hallazgos anteriores al formato.
                AreaId = k == 1 ? patio.Id : null, Comentarios = k == 1 ? "Revisar el lunes" : null,
                // El primero con responsable y puesto; el segundo sin área propia toma la del responsable.
                Responsable = k <= 2 ? responsables[k - 1] : null,
            }).ToList(),
            ResponsableRegistro = new ResponsableRegistro
            {
                LocalId = Guid.NewGuid().ToString(), FechaFirma = new DateOnly(2026, 11, 8), FirmaDigital = ruta,
                Personal = new Personal
                {
                    Nombres = "Jackeline", ApellidoPaterno = "Tugno", ApellidoMaterno = "Guerra", EmpresaId = empresa.Id,
                    Cargo = cargo,
                },
            },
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
        return libro.Worksheet(1);
    }

    private static List<string> Fotos(IXLWorksheet hoja) =>
        hoja.Pictures.Select(p => p.TopLeftCell.Address.ToString()!).ToList();

    [Fact]
    public async Task Llena_el_formato_SIG_FR_056_con_hallazgos_firmas_y_fotos()
    {
        var localId = await CrearAsync(hallazgos: 2, inspectores: 2);
        var res = await Descargar(localId, BaseDePruebaFixture.EmailAdmin);
        Assert.Equal("inspeccion_2026-11-07_10-52_Chilca.xlsx", res.Content.Headers.ContentDisposition!.FileName);
        var hoja = await Hoja(res);

        Assert.Equal("SIG-FR-056", hoja.Cell("U1").GetString());
        Assert.Equal("Av. Principal 123", hoja.Cell("J6").GetString());
        Assert.Equal("Minería", hoja.Cell("O6").GetString());
        Assert.Equal("85", hoja.Cell("S6").GetString());

        // Cabecera: responsables de la inspección, sede, tipo, hora y fecha.
        Assert.Equal("Insp1 Paterno Materno", hoja.Cell("A8").GetString());
        Assert.Equal("Insp2 Paterno Materno", hoja.Cell("A10").GetString());
        Assert.Equal("Chilca", hoja.Cell("J8").GetString());
        Assert.Equal("x", hoja.Cell("Q9").GetString());
        Assert.Equal("", hoja.Cell("O9").GetString());
        Assert.Equal("10:52 AM", hoja.Cell("T8").GetString()); // UTC 15:52 en hora de Lima
        Assert.Equal("07/11/2026", hoja.Cell("U8").GetString());
        Assert.Equal("Verificar", hoja.Cell("A14").GetString());

        // Hallazgos desde la fila 17.
        Assert.Equal(1, hoja.Cell("A17").GetValue<int>());
        Assert.Equal(2, hoja.Cell("A18").GetValue<int>());
        Assert.Equal("Patio de maniobras", hoja.Cell("B17").GetString());
        Assert.Equal("Patio de maniobras", hoja.Cell("B18").GetString()); // sin área propia: la de su responsable
        Assert.Equal("Resp1 Soto - Supervisor SST", hoja.Cell("L17").GetString());
        Assert.Equal("Resp2 Soto", hoja.Cell("L18").GetString());
        Assert.Equal("Cable expuesto 1", hoja.Cell("C17").GetString());
        Assert.Equal("Cable expuesto 2", hoja.Cell("C18").GetString());
        Assert.True(hoja.Cell("C18").IsMerged());
        Assert.True(hoja.Cell("P18").IsMerged());
        Assert.Equal("ALTO", hoja.Cell("I17").GetString());
        Assert.Equal(XLColor.FromHtml("#FF0000"), hoja.Cell("I17").Style.Fill.BackgroundColor);
        Assert.Equal("BAJO", hoja.Cell("I18").GetString());
        Assert.Equal("09/11/2026", hoja.Cell("N17").GetString());
        Assert.Equal("VENCIDO", hoja.Cell("T17").GetString()); // abierto con fecha límite pasada
        // Estado pintado de fondo: vencido rojo (abierto amarillo, cerrado verde).
        Assert.Equal(XLColor.FromHtml("#FF0000"), hoja.Cell("T17").Style.Fill.BackgroundColor);
        Assert.Equal("Revisar el lunes", hoja.Cell("U17").GetString());

        // Lo de abajo baja una fila (2 hallazgos; la plantilla trae 1).
        Assert.Equal("Causa", hoja.Cell("A20").GetString());
        Assert.Equal("Conclusión", hoja.Cell("A22").GetString());
        Assert.Equal("Jackeline Tugno Guerra", hoja.Cell("A25").GetString());
        Assert.Equal("Supervisor SST", hoja.Cell("J25").GetString());
        Assert.Equal("08/11/2026", hoja.Cell("P25").GetString());
        Assert.Equal("$A$1:$U$25", hoja.PageSetup.PrintAreas.Single().RangeAddress.ToString());

        var fotos = Fotos(hoja);
        Assert.Contains("F8", fotos);   // firma del primer responsable
        Assert.Contains("F17", fotos);
        Assert.Contains("F18", fotos);
        Assert.Contains("T25", fotos);  // firma del responsable del registro
    }

    [Fact]
    public async Task Desde_el_tercer_responsable_se_agregan_filas_en_la_cabecera()
    {
        var localId = await CrearAsync(hallazgos: 1, inspectores: 4, tipo: "Comité SST");
        var hoja = await Hoja(await Descargar(localId, BaseDePruebaFixture.EmailAdmin));

        Assert.Equal("Insp3 Paterno Materno", hoja.Cell("A13").GetString());
        Assert.Equal("Insp4 Paterno Materno", hoja.Cell("A14").GetString());
        Assert.True(hoja.Cell("A13").IsMerged());
        Assert.Equal("J8:L14", hoja.Cell("J8").MergedRange().RangeAddress.ToString());
        Assert.Equal("x", hoja.Cell("P11").GetString());
        Assert.Equal("Verificar", hoja.Cell("A16").GetString());
        Assert.Equal("Cable expuesto 1", hoja.Cell("C19").GetString());
        Assert.Equal("Causa", hoja.Cell("A21").GetString());
        Assert.Equal("Jackeline Tugno Guerra", hoja.Cell("A26").GetString());
    }

    [Fact]
    public async Task Un_texto_que_empieza_con_igual_nunca_se_vuelve_formula()
    {
        var localId = await CrearAsync(hallazgos: 1, inspectores: 1, descripcion: "=HYPERLINK(\"http://atacante.test\",\"clic\")");
        var hoja = await Hoja(await Descargar(localId, BaseDePruebaFixture.EmailAdmin));

        var celda = hoja.Cell("C17");
        Assert.False(celda.HasFormula);
        Assert.Equal(XLDataType.Text, celda.DataType);
        Assert.StartsWith("=HYPERLINK", celda.GetString());
    }

    [Fact]
    public async Task Sin_hallazgos_queda_la_fila_vacia_de_la_plantilla()
    {
        var localId = await CrearAsync(hallazgos: 0, inspectores: 1);
        var hoja = await Hoja(await Descargar(localId, BaseDePruebaFixture.EmailAdmin));
        Assert.Equal("", hoja.Cell("C17").GetString());
        Assert.Equal("Causa", hoja.Cell("A19").GetString());
        Assert.Equal("Jackeline Tugno Guerra", hoja.Cell("A24").GetString());
    }

    [Fact]
    public async Task Quien_no_ve_la_inspeccion_recibe_404()
    {
        var localId = await CrearAsync(hallazgos: 1, inspectores: 1);
        Assert.Equal(HttpStatusCode.NotFound, (await Descargar(localId, BaseDePruebaFixture.EmailActivo)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Descargar(Guid.NewGuid().ToString(), BaseDePruebaFixture.EmailAdmin)).StatusCode);
    }
}

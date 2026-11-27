using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services.Directorio;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Insst.Api.Tests;

/// <summary>Sedes y áreas del directorio (.31) que se importan al catálogo.</summary>
[Collection("api")]
public class ImportacionCatalogosTests(ApiConDirectorioFactory factory) : IClassFixture<ApiConDirectorioFactory>
{
    /// <summary>Nombres propios de esta prueba, para no tocar los catálogos que usan las demás.</summary>
    private sealed class Fuente : IFuenteDirectorio
    {
        public bool Configurada => true;
        public Task<IReadOnlyList<FilaDirectorio>> LeerAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<FilaDirectorio>>(
        [
            new("1", "90000001", "A", "B", "Uno", "Operario", "Sede Importada Ñaña", "Área Importada Mantenimiento", "VIGENTE", null, null, null),
            new("2", "90000002", "A", "B", "Dos", "Operario", "SEDE IMPORTADA ÑAÑA", "area importada mantenimiento", "VIGENTE", null, null, null),
            new("3", "90000003", "A", "B", "Tres", "Operario", "Sede Importada Desactivada", null, "VIGENTE", null, null, null),
            new("4", "90000004", "A", "B", "Cuatro", "Operario", "Sede Importada Solo Cesados", "Área Importada Cesada", "CESADO", null, null, null),
        ]);
    }

    [Fact]
    public async Task Crea_solo_las_sedes_y_areas_que_faltan_sin_reactivar_las_desactivadas()
    {
        long empresaId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            empresaId = await db.Empresas.Select(e => e.Id).FirstAsync();
            if (!await db.Fundos.AnyAsync(f => f.Nombre == "Sede Importada Desactivada"))
            {
                db.Fundos.Add(new Fundo { Nombre = "Sede Importada Desactivada", Activo = false });
                await db.SaveChangesAsync();
            }
        }
        var directorio = new DirectorioPersonal(new Fuente(), Options.Create(new OpcionesDirectorio()), NullLogger<DirectorioPersonal>.Instance);
        var importacion = new ImportacionCatalogos(factory.Services.GetRequiredService<IServiceScopeFactory>(), directorio,
            Options.Create(new OpcionesDirectorio { HorasEntreImportaciones = 0 }), NullLogger<ImportacionCatalogos>.Instance);

        var r = await importacion.ImportarAsync(empresaId, sedes: true, areas: true, CancellationToken.None);
        Assert.Equal(2, r.SedesEnDirectorio); // sin repetidos ni sedes de cesados
        Assert.Null(r.Aviso);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Single(await db.Fundos.Where(f => f.Nombre.StartsWith("Sede Importada Ñ")).ToListAsync());
            Assert.False((await db.Fundos.SingleAsync(f => f.Nombre == "Sede Importada Desactivada")).Activo);
            Assert.False(await db.Fundos.AnyAsync(f => f.Nombre == "Sede Importada Solo Cesados"));
            Assert.Single(await db.Areas.Where(a => a.EmpresaId == empresaId && a.Name.StartsWith("Área Importada M")).ToListAsync());
        }

        // Una segunda vez no crea nada.
        var otra = await importacion.ImportarAsync(empresaId, sedes: true, areas: true, CancellationToken.None);
        Assert.Empty(otra.SedesCreadas);
        Assert.Empty(otra.AreasCreadas);
    }

    [Fact]
    public async Task El_boton_exige_permiso_para_crear_sedes_o_areas()
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = BaseDePruebaFixture.EmailActivo, password = BaseDePruebaFixture.Password });
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString();
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/directorio/importar-catalogos") { Content = JsonContent.Create(new { }) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(req)).StatusCode);
    }
}

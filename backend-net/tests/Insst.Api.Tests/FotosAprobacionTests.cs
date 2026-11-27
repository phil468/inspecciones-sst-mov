using Insst.Api.Services;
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
/// Flujo de evidencias: Inés es la inspectora (sin cargo asignado) y Carla la responsable de
/// levantamiento de un hallazgo. Cada prueba crea su propia inspección. Usan personas propias
/// para no cambiar lo que ven las pruebas de descarga.
/// </summary>
[Collection("api")]
public class FotosAprobacionTests : IClassFixture<ApiSinLimiteFactory>
{
    private const string EmailCarla = "carla@prueba.test";
    private const string EmailInes = "ines@prueba.test";
    private static readonly byte[] PngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    private static readonly string Png = "data:image/png;base64," + Convert.ToBase64String(PngBytes);

    private readonly ApiSinLimiteFactory _factory;
    private readonly HttpClient _client;

    public FotosAprobacionTests(ApiSinLimiteFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!db.Users.Any(u => u.Email == EmailCarla))
        {
            var rol = db.Roles.Single(r => r.Name == "Personal");
            var empresa = db.Empresas.First().Id;
            db.Users.AddRange(
                new User
                {
                    Name = "Carla", Email = EmailCarla, Password = BaseDePruebaFixture.HashLaravel,
                    Personal = new Personal { Nombres = "Carla", ApellidoPaterno = "Vega", Dni = "87654321", EmpresaId = empresa },
                    UserRoles = [new UserRole { RoleId = rol.Id }],
                },
                new User
                {
                    Name = "Inés", Email = EmailInes, Password = BaseDePruebaFixture.HashLaravel,
                    Personal = new Personal { Nombres = "Inés", ApellidoPaterno = "Núñez", Dni = "11223344", EmpresaId = empresa, Inspector = true },
                    UserRoles = [new UserRole { RoleId = rol.Id }],
                });
            db.SaveChanges();
        }
    }

    /// <summary>Crea una inspección con un hallazgo con foto inicial; devuelve (id inspección, id hallazgo, ruta foto).</summary>
    private async Task<(long Inspeccion, long Resultado, string Foto)> CrearAsync(string? estadoFotoFinal = null, string? fotoFinal = null)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ines = await db.Personal.SingleAsync(p => p.Dni == "11223344");
        var carla = await db.Personal.SingleAsync(p => p.Dni == "87654321");
        var otro = await db.Users.SingleAsync(u => u.Email == BaseDePruebaFixture.EmailOtro);

        var ruta = $"inspecciones/fotos_iniciales/prueba_{Guid.NewGuid():N}.png";
        var absoluta = Path.Combine(ApiFactory.CarpetaFotos, ruta);
        Directory.CreateDirectory(Path.GetDirectoryName(absoluta)!);
        await File.WriteAllBytesAsync(absoluta, PngBytes);

        var resultado = new ResultadoInspeccion
        {
            LocalId = Guid.NewGuid().ToString(), Descripcion = "Extintor vencido", NivelRiesgo = "Alto",
            RegistroFotograficoInicial = ruta, RegistroFotograficoFinal = fotoFinal, FotoFinalEstado = estadoFotoFinal,
            ResponsableId = carla.Id,
        };
        var inspeccion = new Inspeccion
        {
            LocalId = Guid.NewGuid().ToString(), UserId = otro.Id, EmpresaId = ines.EmpresaId!.Value, NumeroRegistro = "FOTO",
            FechaHoraInspeccion = DateTime.UtcNow, Version = 1, ServerUpdatedAt = DateTime.UtcNow,
            Inspectores = [new InspeccionInspector { LocalId = Guid.NewGuid().ToString(), PersonalId = ines.Id }],
            Resultados = [resultado],
        };
        db.Inspecciones.Add(inspeccion);
        await db.SaveChangesAsync();
        return (inspeccion.Id, resultado.Id, ruta);
    }

    private async Task<T> ConDb<T>(Func<AppDbContext, Task<T>> consulta)
    {
        using var scope = _factory.Services.CreateScope();
        return await consulta(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<HttpResponseMessage> Enviar(HttpMethod metodo, string url, string token, object? cuerpo = null)
    {
        var req = new HttpRequestMessage(metodo, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (cuerpo is not null) req.Content = JsonContent.Create(cuerpo);
        return await _client.SendAsync(req);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task La_foto_solo_la_ve_quien_puede_ver_la_inspeccion()
    {
        var (_, _, ruta) = await CrearAsync();

        var inspectora = await Enviar(HttpMethod.Get, $"/api/v1/fotos?path={Uri.EscapeDataString(ruta)}", await Login(EmailInes));
        Assert.Equal(HttpStatusCode.OK, inspectora.StatusCode);
        Assert.Equal("image/png", inspectora.Content.Headers.ContentType?.MediaType);
        Assert.Equal(PngBytes, await inspectora.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", inspectora.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("private", inspectora.Headers.CacheControl!.ToString());

        // Un usuario de Personal que no participa recibe 404, igual que si no existiera.
        var ajeno = await Enviar(HttpMethod.Get, $"/api/v1/fotos?path={Uri.EscapeDataString(ruta)}", await Login(BaseDePruebaFixture.EmailParaDesactivar));
        Assert.Equal(HttpStatusCode.NotFound, ajeno.StatusCode);
    }

    [Theory]
    [InlineData("../../../appsettings.json")]
    [InlineData("inspecciones/../../secreto.png")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("inspecciones/fotos_iniciales/no-existe.png")]
    public async Task Rutas_inexistentes_o_peligrosas_dan_404(string ruta)
    {
        var res = await Enviar(HttpMethod.Get, $"/api/v1/fotos?path={Uri.EscapeDataString(ruta)}", await Login(BaseDePruebaFixture.EmailAdmin));
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Solo_la_responsable_del_hallazgo_sube_la_foto_final()
    {
        var (inspeccion, resultado, _) = await CrearAsync();
        var versionAntes = await ConDb(db => db.Inspecciones.Where(i => i.Id == inspeccion).Select(i => i.Version).SingleAsync());

        var deInes = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final", await Login(EmailInes), new { foto = Png });
        Assert.Equal(HttpStatusCode.Forbidden, deInes.StatusCode);

        var deCarla = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final", await Login(EmailCarla), new { foto = Png });
        Assert.Equal(HttpStatusCode.OK, deCarla.StatusCode);
        var data = (await Json(deCarla)).GetProperty("data");
        Assert.Equal("pendiente", data.GetProperty("foto_final_estado").GetString());
        var ruta = data.GetProperty("registro_fotografico_final").GetString()!;
        Assert.StartsWith($"inspecciones/fotos_finales/levantamiento_{resultado}_", ruta);
        Assert.True(File.Exists(Path.Combine(ApiFactory.CarpetaFotos, ruta)));

        // La versión sube para que los dispositivos descarguen el cambio.
        var versionDespues = await ConDb(db => db.Inspecciones.Where(i => i.Id == inspeccion).Select(i => i.Version).SingleAsync());
        Assert.True(versionDespues > versionAntes);
    }

    [Fact]
    public async Task Rechaza_una_foto_final_que_no_es_imagen()
    {
        var (_, resultado, _) = await CrearAsync();
        var falsa = "data:image/jpeg;base64," + Convert.ToBase64String("no soy una imagen"u8.ToArray());

        var res = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final", await Login(EmailCarla), new { foto = falsa });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task La_inspectora_aprueba_la_foto_final_y_el_hallazgo_queda_cerrado()
    {
        var (_, resultado, _) = await CrearAsync(estadoFotoFinal: "pendiente", fotoFinal: "inspecciones/fotos_finales/x.png");

        var deCarla = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final/validar", await Login(EmailCarla), new { accion = "aprobar" });
        Assert.Equal(HttpStatusCode.Forbidden, deCarla.StatusCode);

        var ines = await Login(EmailInes);
        var aprobada = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final/validar", ines, new { accion = "aprobar", comentario = "Bien" });
        Assert.Equal(HttpStatusCode.OK, aprobada.StatusCode);
        var data = (await Json(aprobada)).GetProperty("data");
        Assert.Equal("Cerrado", data.GetProperty("estado").GetString());
        Assert.Equal("aprobada", data.GetProperty("foto_final_estado").GetString());
        Assert.Equal(EstadosHallazgo.HoyLima().ToString("yyyy-MM-dd") + "T00:00:00.000000Z", data.GetProperty("fecha_cierre").GetString());
        var aprobador = data.GetProperty("foto_final_aprobador");
        Assert.Equal("Inés", aprobador.GetProperty("nombres").GetString());
        Assert.False(aprobador.TryGetProperty("dni", out _));

        // Cerrado: ya no se aprueba, rechaza ni sube otra foto.
        var otraVez = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final/aprobar", ines, new { accion = "aprobar" });
        Assert.Equal(HttpStatusCode.BadRequest, otraVez.StatusCode);
        var rechazo = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final/aprobar", ines, new { accion = "rechazar" });
        Assert.Equal(HttpStatusCode.BadRequest, rechazo.StatusCode);
        var subir = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final", await Login(EmailCarla), new { foto = Png });
        Assert.Equal(HttpStatusCode.BadRequest, subir.StatusCode);
    }

    [Fact]
    public async Task Tras_un_rechazo_la_responsable_puede_subir_otra_foto()
    {
        var (_, resultado, _) = await CrearAsync(estadoFotoFinal: "pendiente", fotoFinal: "inspecciones/fotos_finales/x.png");

        var rechazo = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final/validar",
            await Login(EmailInes), new { accion = "rechazar", comentario = "Borrosa" });
        Assert.Equal(HttpStatusCode.OK, rechazo.StatusCode);
        Assert.Equal("rechazada", (await Json(rechazo)).GetProperty("data").GetProperty("foto_final_estado").GetString());

        var nueva = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final", await Login(EmailCarla), new { foto = Png });
        Assert.Equal(HttpStatusCode.OK, nueva.StatusCode);
    }

    [Fact]
    public async Task La_inspectora_aprueba_la_foto_inicial()
    {
        var (_, resultado, _) = await CrearAsync();

        var res = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-inicial/aprobar",
            await Login(EmailInes), new { accion = "aprobar" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("aprobada", (await Json(res)).GetProperty("data").GetProperty("foto_inicial_estado").GetString());
    }

    [Theory]
    [InlineData("borrar")]
    [InlineData(null)]
    public async Task Accion_invalida_responde_422(string? accion)
    {
        var (_, resultado, _) = await CrearAsync();
        var res = await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-inicial/aprobar",
            await Login(EmailInes), new { accion });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
    }

    [Fact]
    public async Task Hallazgo_inexistente_responde_404()
    {
        var res = await Enviar(HttpMethod.Post, "/api/v1/resultados/999999/foto-inicial/aprobar",
            await Login(BaseDePruebaFixture.EmailAdmin), new { accion = "aprobar" });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    /// <summary>
    /// Corrige un hallazgo de la auditoría: en Laravel, un usuario sin ficha de personal veía
    /// cualquier inspección con un hallazgo sin responsable, porque null === null.
    /// </summary>
    [Fact]
    public async Task Un_usuario_sin_ficha_no_ve_inspecciones_ajenas_con_hallazgos_sin_responsable()
    {
        var (inspeccion, _, _) = await CrearAsync();

        var sinFicha = await Enviar(HttpMethod.Get, $"/api/v1/inspecciones/{inspeccion}", await Login(BaseDePruebaFixture.EmailParaDesactivar));
        var inspectora = await Enviar(HttpMethod.Get, $"/api/v1/inspecciones/{inspeccion}", await Login(EmailInes));

        Assert.Equal(HttpStatusCode.Forbidden, sinFicha.StatusCode);
        Assert.Equal(HttpStatusCode.OK, inspectora.StatusCode);
        var data = (await Json(inspectora)).GetProperty("data");
        Assert.Equal(JsonValueKind.Null, data.GetProperty("inspectores")[0].GetProperty("cargo_id").ValueKind);
        Assert.True(data.TryGetProperty("responsables_area", out _));
    }

    [Fact]
    public async Task El_historial_no_incluye_datos_personales_del_aprobador()
    {
        var (_, resultado, _) = await CrearAsync(estadoFotoFinal: "pendiente", fotoFinal: "inspecciones/fotos_finales/x.png");
        var ines = await Login(EmailInes);
        await Enviar(HttpMethod.Post, $"/api/v1/resultados/{resultado}/foto-final/validar", ines, new { accion = "aprobar" });

        var res = await Enviar(HttpMethod.Get, $"/api/v1/resultados/{resultado}/aprobaciones", ines);
        var aprobador = (await Json(res)).GetProperty("data").GetProperty("foto_final").GetProperty("aprobador");

        Assert.Equal("Núñez", aprobador.GetProperty("apellido_paterno").GetString());
        Assert.False(aprobador.TryGetProperty("dni", out _));
        Assert.False(aprobador.TryGetProperty("correo_empresa", out _));

        var ajeno = await Enviar(HttpMethod.Get, $"/api/v1/resultados/{resultado}/aprobaciones", await Login(BaseDePruebaFixture.EmailParaDesactivar));
        Assert.Equal(HttpStatusCode.Forbidden, ajeno.StatusCode);
    }
}

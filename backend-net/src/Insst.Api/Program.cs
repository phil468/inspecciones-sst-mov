using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Serialization;
using Insst.Api.Services;
using Insst.Api.Services.Notificaciones;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

// Como servicio de Windows (deploy/instalar-servicio.ps1) el directorio actual es System32:
// la configuración y wwwroot se buscan junto al ejecutable.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService()
        ? AppContext.BaseDirectory : null,
});
builder.Host.UseWindowsService(o => o.ServiceName = "InsstSst");

// Modo servicio (alternativa a IIS): HTTP.sys en lugar de Kestrel comparte los puertos 80 y 443 con
// IIS, cada uno con sus nombres de dominio. Las direcciones van en "Urls" (ver el README).
// Dentro de IIS se ignora (el módulo de IIS define esa variable): la app usa el servidor de IIS.
var dentroDeIis = Environment.GetEnvironmentVariable("ASPNETCORE_IIS_PHYSICAL_PATH") is { Length: > 0 };
var usaHttpSys = builder.Configuration.GetValue<bool>("HttpSys:Activo") && !dentroDeIis;
if (usaHttpSys && OperatingSystem.IsWindows())
{
    builder.WebHost.UseHttpSys();
}

// En producción la cadena llega por variable de entorno (ConnectionStrings__Default), nunca en el repo.
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Falta la cadena de conexión 'Default'.");

// Producción usa SQL Server 2019 (nivel 150): EF no debe generar funciones de versiones
// posteriores (GREATEST, LEAST, JSON nuevo, etc.). Con un servidor más nuevo se puede subir.
var nivelCompatibilidad = builder.Configuration.GetValue("Database:CompatibilityLevel", 150);
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql
        .EnableRetryOnFailure()
        .UseCompatibilityLevel(nivelCompatibilidad)));

builder.Services.AddMemoryCache();
builder.Services.AddScoped<TokenService>();
builder.Services.AddSingleton<LimiteLogin>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<Insst.Api.Services.FotoStorage>();
builder.Services.AddScoped<Insst.Api.Services.PlantillaExcel>();
builder.Services.AddScoped<Insst.Api.Services.ExcelBotiquines>();
// Avisos: el notificador encola los correos en notification_logs y ColaCorreos los envía.
builder.Services.Configure<OpcionesCorreo>(builder.Configuration.GetSection(OpcionesCorreo.Seccion));
builder.Services.Configure<OpcionesNotificaciones>(builder.Configuration.GetSection(OpcionesNotificaciones.Seccion));
// Correo: Microsoft Graph si "Correo:Graph" está completo; si no, SMTP ("Correo:Host").
builder.Services.AddHttpClient<Insst.Api.Services.Entra.TokensMicrosoft>(c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddHttpClient<EnvioCorreoGraph>(c => c.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddScoped<EnvioCorreoSmtp>();
// Fuera de producción ("Entorno": "Pruebas") los correos se marcan y pueden ir solo a "Correo:SoloPara".
builder.Services.AddScoped<IEnvioCorreo>(sp =>
{
    var opciones = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<OpcionesCorreo>>();
    IEnvioCorreo real = opciones.Value.Graph.Configurado
        ? sp.GetRequiredService<EnvioCorreoGraph>()
        : sp.GetRequiredService<EnvioCorreoSmtp>();
    return new EnvioCorreoEntorno(real, sp.GetRequiredService<IConfiguration>(), opciones);
});
// Salud: revisa las credenciales (vencimiento y validez) y avisa a los administradores.
builder.Services.Configure<Insst.Api.Services.Salud.OpcionesSalud>(
    builder.Configuration.GetSection(Insst.Api.Services.Salud.OpcionesSalud.Seccion));
builder.Services.AddScoped<Insst.Api.Services.Salud.RevisionSalud>();
builder.Services.AddSingleton<Insst.Api.Services.Salud.MonitorSalud>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Insst.Api.Services.Salud.MonitorSalud>());
builder.Services.AddSingleton<Insst.Api.Services.Salud.RegistroTareas>();
builder.Services.AddSingleton<Insst.Api.Services.Salud.ReporteDiario>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Insst.Api.Services.Salud.ReporteDiario>());
builder.Services.AddScoped<IEnvioPush, PushSinConfigurar>();
builder.Services.AddScoped<Insst.Api.Services.INotificador, Insst.Api.Services.Notificador>();
// Directorio de personal (base general del .31): ver Services/Directorio y deploy/directorio-personal-31.sql.
builder.Services.Configure<Insst.Api.Services.Directorio.OpcionesDirectorio>(
    builder.Configuration.GetSection(Insst.Api.Services.Directorio.OpcionesDirectorio.Seccion));
builder.Services.AddSingleton<Insst.Api.Services.Directorio.IFuenteDirectorio, Insst.Api.Services.Directorio.FuenteDirectorioSql>();
builder.Services.AddSingleton<Insst.Api.Services.Directorio.DirectorioPersonal>();
builder.Services.AddScoped<Insst.Api.Services.Directorio.CatalogosDelDirectorio>();
builder.Services.AddSingleton<Insst.Api.Services.Directorio.SincronizacionCesados>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Insst.Api.Services.Directorio.SincronizacionCesados>());
builder.Services.AddSingleton<Insst.Api.Services.Directorio.ImportacionCatalogos>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Insst.Api.Services.Directorio.ImportacionCatalogos>());
builder.Services.AddSingleton<Insst.Api.Services.Directorio.InspectoresPorArea>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Insst.Api.Services.Directorio.InspectoresPorArea>());
builder.Services.AddSingleton<ColaCorreos>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ColaCorreos>());
builder.Services.AddHostedService<AvisoVencimientos>();
// Login con Microsoft: el state y la clave de sesión de un solo uso viven en la caché distribuida.
// En memoria basta con una instancia; con varias, cambiar por AddDistributedSqlServerCache.
builder.Services.Configure<Insst.Api.Services.Entra.OpcionesMicrosoft>(
    builder.Configuration.GetSection(Insst.Api.Services.Entra.OpcionesMicrosoft.Seccion));
builder.Services.AddDistributedMemoryCache();
builder.Services.AddHttpClient<Insst.Api.Services.Entra.IClienteMicrosoft, Insst.Api.Services.Entra.ClienteMicrosoft>(
    c => c.Timeout = TimeSpan.FromSeconds(15));

// Fotos: 300 por minuto por usuario, como el limitador "fotos" de Laravel. Una lista de
// inspecciones pide muchas fotos a la vez, por eso es aparte del límite general.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(Insst.Api.Controllers.FotosController.LimiteFotos, http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                ?? http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 300,
                Window = TimeSpan.FromMinutes(1),
            }));
    // Generar el Excel con fotos es costoso: 30 por minuto por usuario.
    o.AddPolicy(Insst.Api.Controllers.InspeccionesController.LimitePlantilla, http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                ?? http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
            }));
    // Login con Microsoft: 20 por minuto por IP en sus tres rutas.
    o.AddPolicy(Insst.Api.Controllers.MicrosoftController.LimiteMicrosoft, http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("Microsoft:LimitePorMinuto", 20),
                Window = TimeSpan.FromMinutes(1),
            }));
    // Cada envío manual encola correos para varias personas: 10 por minuto por usuario.
    o.AddPolicy(Insst.Api.Controllers.NotificacionesController.LimiteNotificaciones, http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                ?? http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("Notificaciones:LimitePorMinuto", 10),
                Window = TimeSpan.FromMinutes(1),
            }));
    // Formulario público de botiquines (QR), por IP y por minuto: consultar, comprobar el DNI y registrar.
    void LimitePublico(string politica, string clave, int porMinuto) => o.AddPolicy(politica, http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue(clave, porMinuto),
                Window = TimeSpan.FromMinutes(1),
            }));
    LimitePublico(Insst.Api.Controllers.BotiquinPublicoController.LimiteConsulta, "Botiquines:LimiteConsulta", 60);
    LimitePublico(Insst.Api.Controllers.BotiquinPublicoController.LimiteDni, "Botiquines:LimiteDni", 10);
    LimitePublico(Insst.Api.Controllers.BotiquinPublicoController.LimiteRegistro, "Botiquines:LimiteRegistro", 5);
});

builder.Services
    .AddAuthentication(TokenAuthenticationHandler.Esquema)
    .AddScheme<AuthenticationSchemeOptions, TokenAuthenticationHandler>(TokenAuthenticationHandler.Esquema, null);
builder.Services.AddAuthorization();

// Mismos orígenes que config/cors.php del backend Laravel.
var origenes = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(origenes).AllowAnyHeader().AllowAnyMethod().AllowCredentials()
        // El nombre del Excel (fecha, hora de Lima y sede) va en Content-Disposition.
        .WithExposedHeaders("Content-Disposition")));

// Controladores MVC que devuelven JSON en snake_case, igual que la API de Laravel,
// para que la app Ionic funcione sin cambios.
builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        o.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower;
        o.JsonSerializerOptions.Converters.Add(new FechaHoraUtcConverter());
        o.JsonSerializerOptions.Converters.Add(new FechaConverter());
    })
    .ConfigureApiBehaviorOptions(o =>
    {
        // Errores de validación con el formato de Laravel: 422 { message, errors }.
        o.InvalidModelStateResponseFactory = context =>
        {
            var errores = context.ModelState
                .Where(e => e.Value?.Errors.Count > 0)
                .ToDictionary(
                    e => JsonNamingPolicy.SnakeCaseLower.ConvertName(e.Key.Replace("$.", string.Empty)),
                    e => e.Value!.Errors.Select(x => string.IsNullOrEmpty(x.ErrorMessage) ? "Valor no válido." : x.ErrorMessage).ToArray());
            var mensaje = errores.Values.FirstOrDefault()?.FirstOrDefault() ?? "Datos no válidos.";
            return new UnprocessableEntityObjectResult(new { message = mensaje, errors = errores });
        };
    });
builder.Services.AddOpenApi();

// Avisos en tiempo real a las apps abiertas (ver Services/AvisosEnVivo.cs).
builder.Services.AddSignalR();
builder.Services.AddSingleton<IAvisosEnVivo, AvisosEnVivo>();

var app = builder.Build();

// Comando de consola: dotnet Insst.Api.dll crear-admin --email ... (no levanta el servidor).
if (args.Length > 0 && args[0] == ComandoAdministrador.Nombre)
{
    Environment.Exit(await ComandoAdministrador.EjecutarAsync(app.Services, args));
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Si se publica como subaplicación de IIS (/algo), la ruta la pone IIS. "PathBase" sirve para reproducirla
// fuera de IIS (probar el paquete en local o detrás de un proxy inverso).
if (builder.Configuration["PathBase"] is { Length: > 0 } rutaBase)
{
    app.UsePathBase(rutaBase);
}
// Explícito, para que las rutas se resuelvan después de quitar la ruta base.
app.UseRouting();

// La app también responde por http en la IP interna (192.168.200.71:8006, en IIS o con HTTP.sys),
// así que solo se pasa a HTTPS quien entra por el dominio público. Sin dominio, la redirección normal.
if ((app.Configuration["DominioHttps"] ?? app.Configuration["HttpSys:DominioHttps"]) is { Length: > 0 } dominioHttps)
{
    app.Use(async (contexto, siguiente) =>
    {
        var pedido = contexto.Request;
        if (!pedido.IsHttps && string.Equals(pedido.Host.Host, dominioHttps, StringComparison.OrdinalIgnoreCase))
        {
            contexto.Response.Redirect(
                $"https://{dominioHttps}{pedido.PathBase}{pedido.Path}{pedido.QueryString}", permanent: false, preserveMethod: true);
            return;
        }
        await siguiente();
    });
}
else if (!usaHttpSys)
{
    app.UseHttpsRedirection();
}

// En IIS la API sirve también la app Ionic compilada (wwwroot), en la misma dirección: así no
// hace falta CORS. index.html nunca se guarda en caché para que una versión nueva llegue al
// recargar; los demás archivos llevan un hash en el nombre y pueden guardarse.
var archivosApp = new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        if (c.File.Name.Equals("index.html", StringComparison.OrdinalIgnoreCase))
            c.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
    },
};
app.UseDefaultFiles();
app.UseStaticFiles(archivosApp);

// APK de Android: carpeta «descargas» junto a la API (el despliegue no la toca). Sin caché, para
// que al publicar una versión nueva se descargue la nueva.
var carpetaDescargas = Insst.Api.Controllers.AppMovilController.RutaCarpeta(app.Environment);
Directory.CreateDirectory(carpetaDescargas);
var tiposDescarga = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
tiposDescarga.Mappings[".apk"] = "application/vnd.android.package-archive";
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(carpetaDescargas),
    RequestPath = "/" + Insst.Api.Controllers.AppMovilController.Carpeta,
    ContentTypeProvider = tiposDescarga,
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
});

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.MapHub<AvisosHub>("/hubs/avisos");
// Las rutas de la app (/personal, /inspecciones/...) las resuelve Angular: devuelven index.html.
// Lo que empieza por api/ u hubs/ nunca cae aquí, para que una ruta de API inexistente dé 404.
app.MapFallbackToFile("{*ruta:regex(^(?!(api|hubs)(/|$)).*$):nonfile}", "index.html", archivosApp);

app.Run();

/// <summary>Visible para las pruebas de integración.</summary>
public partial class Program;

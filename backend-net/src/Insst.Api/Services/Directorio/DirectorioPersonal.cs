using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Insst.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Services.Directorio;

/// <summary>
/// Directorio de personal de la empresa, leído de la base general (GNRLMOVITECNICA en el .31) por
/// la vista dbo.vw_personal_directorio, con un login de solo lectura (ver deploy/directorio-personal-31.sql).
///
/// Es un módulo aparte a propósito: no depende de las tablas de la app, salvo la tarea que marca
/// cesados. Así se puede mover más adelante a un servicio de APIs independiente.
/// </summary>
public class OpcionesDirectorio
{
    public const string Seccion = "Directorio";

    /// <summary>Cadena de conexión al .31. Vacía: el directorio queda desactivado (responde 503).</summary>
    public string? Conexion { get; set; }
    public string Vista { get; set; } = "dbo.vw_personal_directorio";
    /// <summary>Cada cuánto se vuelve a leer la vista (la lista se guarda en memoria entretanto).</summary>
    public int MinutosEnMemoria { get; set; } = 10;
    /// <summary>Cada cuánto se marcan como cesados en la app los cesados recientes. 0 = nunca.</summary>
    public int MinutosEntreCesados { get; set; } = 60;
    /// <summary>Cada cuántas horas se importan al catálogo las sedes y áreas nuevas del directorio. 0 = nunca.</summary>
    public int HorasEntreImportaciones { get; set; } = 24;

    /// <summary>Áreas del directorio cuyo personal es inspector (se compara sin tildes ni mayúsculas).</summary>
    public string[] AreasInspectoras { get; set; } = ["SSOMAC"];

    /// <summary>Dominio de los correos corporativos: solo esos se toman del directorio y abren cuentas solas.</summary>
    public string DominioCorporativo { get; set; } = "movitecnica.com.pe";

    public bool EsAreaInspectora(string? area)
    {
        var a = TextoBusqueda.Normalizar(area);
        return a.Length > 0 && AreasInspectoras.Any(x => TextoBusqueda.Normalizar(x) == a);
    }

    public bool EsCorreoCorporativo(string? correo) =>
        !string.IsNullOrWhiteSpace(correo)
        && correo.Trim().EndsWith("@" + DominioCorporativo.TrimStart('@'), StringComparison.OrdinalIgnoreCase);

    /// <summary>El correo del directorio, solo si es corporativo (en minúsculas y sin espacios).</summary>
    public string? CorreoCorporativo(string? correo) => EsCorreoCorporativo(correo) ? correo!.Trim().ToLowerInvariant() : null;
    public int SegundosConsulta { get; set; } = 30;
}

/// <summary>Una persona tal como viene de la vista.</summary>
public record FilaDirectorio(
    string? Codigo, string Documento, string? ApellidoPaterno, string? ApellidoMaterno, string? Nombres,
    string? Puesto, string? Sede, string? Area, string? Estado, string? Correo, string? CorreoPersonal,
    DateOnly? FechaCese)
{
    public bool Vigente => string.Equals(Estado?.Trim(), "VIGENTE", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Origen de los datos. En las pruebas se reemplaza por una lista fija.</summary>
public interface IFuenteDirectorio
{
    bool Configurada { get; }
    Task<IReadOnlyList<FilaDirectorio>> LeerAsync(CancellationToken ct);
}

public class FuenteDirectorioSql(IOptions<OpcionesDirectorio> opciones) : IFuenteDirectorio
{
    private readonly OpcionesDirectorio _o = opciones.Value;

    public bool Configurada => !string.IsNullOrWhiteSpace(_o.Conexion);

    public async Task<IReadOnlyList<FilaDirectorio>> LeerAsync(CancellationToken ct)
    {
        // El nombre de la vista viene de la configuración del servidor, no del usuario; aun así se
        // valida para que no pueda ser otra cosa que "esquema.nombre".
        if (!System.Text.RegularExpressions.Regex.IsMatch(_o.Vista, @"^[A-Za-z_][A-Za-z0-9_]*\.[A-Za-z_][A-Za-z0-9_]*$"))
            throw new InvalidOperationException("Directorio:Vista no es un nombre válido (esquema.vista).");

        await using var conexion = new SqlConnection(_o.Conexion);
        await conexion.OpenAsync(ct);
        await using var comando = conexion.CreateCommand();
        comando.CommandTimeout = _o.SegundosConsulta;
        comando.CommandText = $"""
            SELECT codigo, documento, apellido_paterno, apellido_materno, nombres, puesto, sede, area,
                   estado, correo, correo_personal, fecha_cese
            FROM {_o.Vista}
            """;
        var filas = new List<FilaDirectorio>();
        await using var lector = await comando.ExecuteReaderAsync(ct);
        while (await lector.ReadAsync(ct))
        {
            string? Texto(int i) => lector.IsDBNull(i) ? null : Convert.ToString(lector.GetValue(i), CultureInfo.InvariantCulture)?.Trim() is { Length: > 0 } t ? t : null;
            var documento = Texto(1);
            if (documento is null) continue; // sin documento no se puede identificar a nadie
            DateOnly? cese = lector.IsDBNull(11) ? null : DateOnly.FromDateTime(Convert.ToDateTime(lector.GetValue(11), CultureInfo.InvariantCulture));
            filas.Add(new FilaDirectorio(Texto(0), documento, Texto(2), Texto(3), Texto(4), Texto(5), Texto(6),
                Texto(7), Texto(8), Texto(9), Texto(10), cese));
        }
        return filas;
    }
}

/// <summary>Normaliza texto para buscar: minúsculas, sin tildes y con un solo espacio.</summary>
public static class TextoBusqueda
{
    public static string Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return "";
        var sinTildes = new StringBuilder(texto.Length);
        foreach (var c in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sinTildes.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', sinTildes.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>El documento sin ceros a la izquierda, para comparar "00469781" con "469781".</summary>
    public static string ClaveDocumento(string? documento) =>
        Normalizar(documento).Replace(" ", "").TrimStart('0');
}

/// <summary>Lista en memoria, con su versión, y la búsqueda flexible.</summary>
public sealed class DirectorioPersonal(IFuenteDirectorio fuente, IOptions<OpcionesDirectorio> opciones, ILogger<DirectorioPersonal> log)
{
    public sealed record Instantanea(
        IReadOnlyList<FilaDirectorio> Vigentes, IReadOnlyList<FilaDirectorio> Cesados, string Version, DateTime LeidaEn,
        IReadOnlyList<string> Indices);

    private readonly SemaphoreSlim _candado = new(1, 1);
    private Instantanea? _actual;

    public bool Configurado => fuente.Configurada;

    /// <summary>
    /// La lista vigente. Se vuelve a leer cuando pasan los minutos configurados; si la base general
    /// no responde, se sigue usando la última lista leída (y solo falla si nunca se pudo leer).
    /// </summary>
    public async Task<Instantanea> ObtenerAsync(CancellationToken ct)
    {
        var minutos = Math.Max(1, opciones.Value.MinutosEnMemoria);
        if (_actual is { } a && DateTime.UtcNow - a.LeidaEn < TimeSpan.FromMinutes(minutos)) return a;

        await _candado.WaitAsync(ct);
        try
        {
            if (_actual is { } b && DateTime.UtcNow - b.LeidaEn < TimeSpan.FromMinutes(minutos)) return b;
            try
            {
                _actual = Construir(await fuente.LeerAsync(ct));
            }
            catch (Exception ex) when (_actual is not null && ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudo leer el directorio de personal; se usa la lista anterior");
                _actual = _actual with { LeidaEn = DateTime.UtcNow.AddMinutes(-minutos + 1) }; // reintenta en 1 min
            }
            return _actual;
        }
        finally { _candado.Release(); }
    }

    private static Instantanea Construir(IReadOnlyList<FilaDirectorio> filas)
    {
        // Un documento repetido (no debería pasar): gana la fila vigente.
        var vigentes = filas.Where(f => f.Vigente)
            .GroupBy(f => TextoBusqueda.ClaveDocumento(f.Documento)).Select(g => g.First())
            .OrderBy(f => f.ApellidoPaterno).ThenBy(f => f.ApellidoMaterno).ThenBy(f => f.Nombres)
            .ToList();
        var clavesVigentes = vigentes.Select(f => TextoBusqueda.ClaveDocumento(f.Documento)).ToHashSet();
        var cesados = filas.Where(f => !f.Vigente && !clavesVigentes.Contains(TextoBusqueda.ClaveDocumento(f.Documento)))
            .GroupBy(f => TextoBusqueda.ClaveDocumento(f.Documento)).Select(g => g.First()).ToList();
        var indices = vigentes.Select(f => TextoBusqueda.Normalizar(
            $"{f.Documento} {TextoBusqueda.ClaveDocumento(f.Documento)} {f.ApellidoPaterno} {f.ApellidoMaterno} {f.Nombres}")).ToList();

        // La versión cambia solo si cambian los datos: los dispositivos no vuelven a descargar en vano.
        var json = JsonSerializer.SerializeToUtf8Bytes(new { vigentes, cesados });
        var version = Convert.ToHexString(SHA256.HashData(json))[..16].ToLowerInvariant();
        return new Instantanea(vigentes, cesados, version, DateTime.UtcNow, indices);
    }

    /// <summary>
    /// Cada palabra escrita debe aparecer (al inicio de alguna palabra) en el documento, los apellidos
    /// o los nombres, en cualquier orden: "juan perez", "perez juan" y "per jua" encuentran lo mismo.
    /// </summary>
    public static IEnumerable<FilaDirectorio> Buscar(Instantanea datos, string? consulta, int limite)
    {
        var palabras = TextoBusqueda.Normalizar(consulta).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (palabras.Length == 0) return [];
        var resultados = new List<(FilaDirectorio Fila, int Puntaje)>();
        for (var i = 0; i < datos.Vigentes.Count; i++)
        {
            var indice = datos.Indices[i];
            var palabrasIndice = indice.Split(' ');
            var puntaje = 0;
            var todas = true;
            foreach (var p in palabras)
            {
                if (palabrasIndice.Any(w => w == p)) puntaje += 3;
                else if (palabrasIndice.Any(w => w.StartsWith(p, StringComparison.Ordinal))) puntaje += 2;
                else if (p.Length >= 3 && indice.Contains(p, StringComparison.Ordinal)) puntaje += 1;
                else { todas = false; break; }
            }
            if (todas) resultados.Add((datos.Vigentes[i], puntaje));
        }
        return resultados.OrderByDescending(r => r.Puntaje).Take(Math.Clamp(limite, 1, 50)).Select(r => r.Fila);
    }
}

/// <summary>
/// Marca como cesado en la app al personal que la base general reporta cesado en los últimos días.
/// Solo actualiza a quien ya existe en la app (por documento); nunca crea a nadie.
/// </summary>
public sealed class SincronizacionCesados(
    IServiceScopeFactory scopes, DirectorioPersonal directorio, IOptions<OpcionesDirectorio> opciones,
    ILogger<SincronizacionCesados> log, Salud.RegistroTareas? registro = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var minutos = opciones.Value.MinutosEntreCesados;
        if (minutos <= 0 || !directorio.Configurado) return;
        await Task.Delay(TimeSpan.FromMinutes(1), ct); // deja arrancar la app primero
        while (!ct.IsCancellationRequested)
        {
            try { await AplicarAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudieron marcar los cesados del directorio");
                registro?.Registrar(Salud.RegistroTareas.Cesados, false, ex.Message);
            }
            await Task.Delay(TimeSpan.FromMinutes(minutos), ct);
        }
    }

    /// <summary>Devuelve cuántas personas se marcaron como cesadas.</summary>
    public async Task<int> AplicarAsync(CancellationToken ct)
    {
        var datos = await directorio.ObtenerAsync(ct);
        if (datos.Cesados.Count == 0)
        {
            registro?.Registrar(Salud.RegistroTareas.Cesados, true, $"{datos.Vigentes.Count} personas vigentes leídas; ningún cesado reciente.");
            return 0;
        }
        var cesados = datos.Cesados.ToDictionary(f => TextoBusqueda.ClaveDocumento(f.Documento));

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var activos = await db.Personal.Where(p => p.Cesado == 0 && p.Dni != null).ToListAsync(ct);
        var marcados = 0;
        foreach (var p in activos)
        {
            if (!cesados.TryGetValue(TextoBusqueda.ClaveDocumento(p.Dni), out var fila)) continue;
            p.Cesado = 1;
            p.FechaCese = fila.FechaCese ?? DateOnly.FromDateTime(DateTime.UtcNow);
            marcados++;
        }
        var usuarios = 0;
        if (marcados > 0)
        {
            await db.SaveChangesAsync(ct);
            log.LogInformation("Directorio: {Cantidad} persona(s) marcada(s) como cesada(s)", marcados);
        }
        // Sus usuarios quedan inactivos (también los de quienes cesaron antes y siguen con usuario activo).
        var cesadosConUsuario = await db.Users.Where(u => u.Activo && u.PersonalId != null && u.Personal!.Cesado == 1)
            .Select(u => u.PersonalId!.Value).Distinct().ToListAsync(ct);
        if (cesadosConUsuario.Count > 0)
        {
            usuarios = (await CuentasUsuario.InactivarDePersonalAsync(db, cesadosConUsuario,
                scope.ServiceProvider.GetService<IAvisosEnVivo>(), ct)).Count;
            log.LogInformation("Directorio: {Cantidad} usuario(s) de personal cesado inactivado(s)", usuarios);
        }
        registro?.Registrar(Salud.RegistroTareas.Cesados, true,
            $"{datos.Vigentes.Count} personas vigentes leídas; {marcados} marcada(s) como cesada(s) en la app"
            + (usuarios > 0 ? $"; {usuarios} usuario(s) inactivado(s)." : "."));
        return marcados;
    }
}

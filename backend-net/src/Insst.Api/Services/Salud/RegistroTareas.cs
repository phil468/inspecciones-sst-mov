namespace Insst.Api.Services.Salud;

/// <summary>Una corrida de una tarea programada (o del botón que la lanza a mano).</summary>
public record EjecucionTarea(string Tarea, DateTime Cuando, bool Ok, string Detalle, bool Manual);

/// <summary>
/// Lo que hicieron las tareas automáticas (importación de sedes y áreas, cesados del directorio),
/// para el reporte diario. Vive en memoria: tras reiniciar la app empieza de cero, y el reporte lo
/// indica.
/// </summary>
public sealed class RegistroTareas
{
    public const string SedesYAreas = "Sedes y áreas del directorio (.31)";
    public const string Cesados = "Personal cesado del directorio (.31)";
    public const string InspectoresPorArea = "Inspectores por área (SSOMAC) del directorio (.31)";

    /// <summary>Tareas que deben correr al menos una vez al día (si están activas).</summary>
    public static readonly string[] Diarias = [SedesYAreas, Cesados, InspectoresPorArea];

    private readonly List<EjecucionTarea> _ejecuciones = [];
    private readonly Lock _candado = new();

    public DateTime ArrancoEn { get; } = DateTime.UtcNow;

    public void Registrar(string tarea, bool ok, string detalle, bool manual = false)
    {
        lock (_candado)
        {
            _ejecuciones.Add(new EjecucionTarea(tarea, DateTime.UtcNow, ok, detalle, manual));
            // Solo hace falta lo último: una semana como máximo.
            var limite = DateTime.UtcNow.AddDays(-7);
            _ejecuciones.RemoveAll(e => e.Cuando < limite);
        }
    }

    public IReadOnlyList<EjecucionTarea> Desde(DateTime desdeUtc)
    {
        lock (_candado) return _ejecuciones.Where(e => e.Cuando >= desdeUtc).ToList();
    }

    public EjecucionTarea? Ultima(string tarea)
    {
        lock (_candado) return _ejecuciones.LastOrDefault(e => e.Tarea == tarea);
    }
}

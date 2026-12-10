using System.Globalization;
using ClosedXML.Excel;
using Insst.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services;

/// <summary>
/// Formato SIG-FR-056 "Inspecciones internas de SST" de Movitecnica (Recursos/sig-fr-056.xlsx),
/// lleno con los datos de una inspección.
///
/// La plantilla trae dos filas de responsables de la inspección (8-9 y 10-12) y una fila de
/// hallazgo (17). Si hay más, se agregan filas con el mismo formato y lo de abajo baja.
/// Todo texto se guarda como texto: un "=..." recibido de un dispositivo nunca se vuelve fórmula.
/// </summary>
public class PlantillaExcel(AppDbContext db, FotoStorage fotos, ILogger<PlantillaExcel> log)
{
    public const string Recurso = "sig-fr-056.xlsx";

    // Filas de la plantilla.
    private const int FilaResponsable1 = 8;
    private const int FilaResponsable2 = 10;
    private const int UltimaFilaResponsables = 12;
    private const int FilaHallazgo = 17;
    private const int FilaCausa = 19;
    private const int FilaConclusiones = 21;
    private const int FilaRegistro = 24;

    private const double AltoFilaResponsable = 38;
    private const double AltoFilaHallazgo = 150;
    private const int Margen = 4;

    private static readonly CultureInfo Cultura = CultureInfo.InvariantCulture;

    private sealed record Persona(string? Name, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno)
    {
        /// <summary>Como en el formato: nombres y luego apellidos.</summary>
        public string Completo()
        {
            var armado = string.Join(' ', new[] { Nombres, ApellidoPaterno, ApellidoMaterno }
                .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
            return armado.Length > 0 ? armado : Name?.Trim() ?? string.Empty;
        }
    }

    /// <summary>Imagen pendiente de insertar, centrada dentro del rango indicado.</summary>
    private sealed record Imagen(string Rango, string? Valor);

    public async Task<(byte[] Contenido, string Nombre)?> GenerarAsync(long inspeccionId, CancellationToken ct)
    {
        var i = await db.Inspecciones.AsNoTracking().Where(x => x.Id == inspeccionId)
            .Select(x => new
            {
                x.Id, x.RazonSocial, x.Ruc, x.Domicilio, x.ActividadEconomica, x.FundoId, x.SedeOtro,
                x.FechaHoraInspeccion, x.TipoInspeccion, x.TipoInspeccionOtro, x.Objetivo, x.DescripcionCausa,
                x.ConclusionesRecomendaciones,
                Empresa = x.Empresa == null ? null : new { x.Empresa.RazonSocial, x.Empresa.Ruc, x.Empresa.Domicilio, x.Empresa.ActividadEconomica },
                Area = x.Area == null ? null : x.Area.Name,
                Areas = x.Areas.Where(a => a.Area != null).OrderBy(a => a.Id).Select(a => a.Area!.Name).ToList(),
                Inspectores = x.Inspectores.Where(a => a.Personal != null).OrderBy(a => a.Id)
                    .Select(a => new
                    {
                        Persona = new Persona(a.Personal!.Name, a.Personal.Nombres, a.Personal.ApellidoPaterno, a.Personal.ApellidoMaterno),
                        a.FirmaDigital,
                    }).ToList(),
                Registro = x.ResponsableRegistro == null ? null : new
                {
                    Persona = x.ResponsableRegistro.Personal == null ? null : new Persona(x.ResponsableRegistro.Personal.Name,
                        x.ResponsableRegistro.Personal.Nombres, x.ResponsableRegistro.Personal.ApellidoPaterno,
                        x.ResponsableRegistro.Personal.ApellidoMaterno),
                    Cargo = x.ResponsableRegistro.Personal == null || x.ResponsableRegistro.Personal.Cargo == null
                        ? null : x.ResponsableRegistro.Personal.Cargo.Name,
                    x.ResponsableRegistro.FechaFirma, x.ResponsableRegistro.FirmaDigital,
                },
                Resultados = x.Resultados.OrderBy(r => r.Id).Select(r => new
                {
                    r.Descripcion, r.NivelRiesgo, r.AccionTomar, r.Estado, r.FechaLimite, r.Comentarios,
                    r.RegistroFotograficoInicial, r.RegistroFotograficoFinal,
                    Area = r.Area == null ? null : r.Area.Name,
                    Responsable = r.Responsable == null ? null
                        : new Persona(r.Responsable.Name, r.Responsable.Nombres, r.Responsable.ApellidoPaterno, r.Responsable.ApellidoMaterno),
                    PuestoResponsable = r.Responsable == null || r.Responsable.Cargo == null ? null : r.Responsable.Cargo.Name,
                    AreaResponsable = r.Responsable == null || r.Responsable.Area == null ? null : r.Responsable.Area.Name,
                }).ToList(),
            })
            .AsSplitQuery()
            .FirstOrDefaultAsync(ct);
        if (i is null) return null;

        // fundo_id no tiene clave foránea (esquema original): la sede se busca aparte.
        var sede = i.FundoId is { } fundoId
            ? await db.Fundos.AsNoTracking().Where(f => f.Id == fundoId)
                .Select(f => new { f.Nombre, f.NumeroTrabajadores }).FirstOrDefaultAsync(ct)
            : null;

        using var plantilla = typeof(PlantillaExcel).Assembly.GetManifestResourceStream(Recurso)
            ?? throw new InvalidOperationException($"Falta el recurso {Recurso}");
        using var libro = new XLWorkbook(plantilla);
        var hoja = libro.Worksheet(1);
        var imagenes = new List<Imagen>();

        // 1) Datos del empleador.
        Texto(hoja, "A6", i.RazonSocial ?? i.Empresa?.RazonSocial);
        Texto(hoja, "F6", i.Ruc ?? i.Empresa?.Ruc);
        Texto(hoja, "J6", i.Domicilio ?? i.Empresa?.Domicilio);
        Texto(hoja, "O6", i.ActividadEconomica ?? i.Empresa?.ActividadEconomica);
        Texto(hoja, "S6", sede?.NumeroTrabajadores?.ToString(Cultura));

        // 2) Responsables de la inspección (los inspectores), cada uno con su firma al lado.
        //    La plantilla trae dos filas; desde el tercero se agregan filas debajo de la 12.
        var extra = Math.Max(0, i.Inspectores.Count - 2);
        if (extra > 0) AgregarFilasDeResponsables(hoja, extra);
        var finResponsables = UltimaFilaResponsables + extra;
        for (var k = 0; k < i.Inspectores.Count; k++)
        {
            var x = i.Inspectores[k];
            var fila = k switch { 0 => FilaResponsable1, 1 => FilaResponsable2, _ => UltimaFilaResponsables + k - 1 };
            var (desde, hasta) = k switch
            {
                0 => (FilaResponsable1, FilaResponsable2 - 1),
                1 => (FilaResponsable2, UltimaFilaResponsables),
                _ => (fila, fila),
            };
            Texto(hoja, $"A{fila}", x.Persona.Completo());
            imagenes.Add(new Imagen($"F{desde}:I{hasta}", x.FirmaDigital));
        }

        var nombreSede = sede?.Nombre ?? i.SedeOtro;
        Texto(hoja, "J8", nombreSede);
        switch (i.TipoInspeccion)
        {
            case "Planeada": Texto(hoja, "O9", "x"); break;
            case "No Planeada": Texto(hoja, "Q9", "x"); break;
            case "Gerencia": Texto(hoja, "N11", "x"); break;
            case "Comité SST": Texto(hoja, "P11", "x"); break;
            case "Otro":
                Texto(hoja, "R11", string.IsNullOrWhiteSpace(i.TipoInspeccionOtro) ? "x" : i.TipoInspeccionOtro);
                hoja.Cell("R11").Style.Alignment.ShrinkToFit = true;
                break;
        }
        // La fecha se guarda en UTC; el formato va siempre en hora de Lima.
        DateTime? fechaLima = i.FechaHoraInspeccion is { } utc ? EstadosHallazgo.Lima(utc) : null;
        if (fechaLima is { } fecha)
        {
            Texto(hoja, "T8", fecha.ToString("hh:mm tt", Cultura));
            Texto(hoja, "U8", fecha.ToString("dd/MM/yyyy", Cultura));
        }
        Texto(hoja, $"A{14 + extra}", i.Objetivo);

        // 3) Hallazgos: uno por fila desde la 17, con el formato de esa fila.
        var filaHallazgo = FilaHallazgo + extra;
        var n = i.Resultados.Count;
        if (n > 1) AgregarFilasDeHallazgos(hoja, filaHallazgo, n - 1);
        var areasInspeccion = i.Areas.Count > 0 ? string.Join(", ", i.Areas) : i.Area;
        var hoy = EstadosHallazgo.HoyLima();
        for (var k = 0; k < n; k++)
        {
            var r = i.Resultados[k];
            var fila = filaHallazgo + k;
            Numero(hoja, $"A{fila}", k + 1);
            // El área es la del responsable; los hallazgos sin área propia usan esa o, si no, la de la inspección.
            Texto(hoja, $"B{fila}", r.Area ?? r.AreaResponsable ?? areasInspeccion);
            Texto(hoja, $"C{fila}", r.Descripcion);
            NivelDeRiesgo(hoja.Cell($"I{fila}"), r.NivelRiesgo);
            Texto(hoja, $"J{fila}", r.AccionTomar);
            // RESPONSABLE DE LA IMPLEMENTACIÓN: "Nombre - Puesto".
            Texto(hoja, $"L{fila}", r.Responsable is null ? null
                : string.IsNullOrWhiteSpace(r.PuestoResponsable) ? r.Responsable.Completo()
                : $"{r.Responsable.Completo()} - {r.PuestoResponsable.Trim()}");
            Texto(hoja, $"N{fila}", r.FechaLimite?.ToString("dd/MM/yyyy", Cultura));
            EstadoDelHallazgo(hoja.Cell($"T{fila}"), EstadosHallazgo.Mostrar(r.Estado, r.FechaLimite, hoy));
            Texto(hoja, $"U{fila}", r.Comentarios);
            imagenes.Add(new Imagen($"F{fila}:H{fila}", r.RegistroFotograficoInicial));
            imagenes.Add(new Imagen($"P{fila}:S{fila}", r.RegistroFotograficoFinal));
        }

        // 4) Causa, conclusiones y responsable del registro.
        var desplazamiento = extra + Math.Max(n, 1) - 1;
        Texto(hoja, $"A{FilaCausa + desplazamiento}", i.DescripcionCausa);
        Texto(hoja, $"A{FilaConclusiones + desplazamiento}", i.ConclusionesRecomendaciones);
        var filaRegistro = FilaRegistro + desplazamiento;
        if (i.Registro is { } reg)
        {
            Texto(hoja, $"A{filaRegistro}", reg.Persona?.Completo());
            Texto(hoja, $"J{filaRegistro}", reg.Cargo);
            Texto(hoja, $"P{filaRegistro}", reg.FechaFirma?.ToString("dd/MM/yyyy", Cultura));
            imagenes.Add(new Imagen($"T{filaRegistro}:U{filaRegistro}", reg.FirmaDigital));
        }
        hoja.PageSetup.PrintAreas.Clear();
        hoja.PageSetup.PrintAreas.Add($"A1:U{filaRegistro}");
        // Si los hallazgos ocupan varias páginas, cada una repite los títulos de la tabla.
        hoja.PageSetup.SetRowsToRepeatAtTop(filaHallazgo - 1, filaHallazgo - 1);
        SaltoAntesDelCierre(hoja, FilaCausa - 1 + desplazamiento, filaRegistro);

        // 5) Imágenes al final, ya en su fila definitiva.
        foreach (var imagen in imagenes)
            await InsertarImagenAsync(hoja, imagen.Rango, imagen.Valor, fotos, log, $"inspección {i.Id}", ct);

        using var salida = new MemoryStream();
        libro.SaveAs(salida);
        return (salida.ToArray(), NombreArchivo(fechaLima, nombreSede, i.Id));
    }

    /// <summary>inspeccion_2026-11-27_09-30_Chilca.xlsx (fecha y hora de Lima). Sin fecha: inspeccion_{id}.</summary>
    public static string NombreArchivo(DateTime? fechaLima, string? sede, long id)
    {
        var partes = new List<string> { "inspeccion" };
        if (fechaLima is { } f)
        {
            partes.Add(f.ToString("yyyy-MM-dd", Cultura));
            partes.Add(f.ToString("HH-mm", Cultura));
        }
        else partes.Add(id.ToString(Cultura));
        if (!string.IsNullOrWhiteSpace(sede)) partes.Add(sede.Trim());
        var nombre = string.Join('_', partes);
        var invalidos = Path.GetInvalidFileNameChars();
        return string.Concat(nombre.Select(c => invalidos.Contains(c) || c is '"' ? '_' : c)) + ".xlsx";
    }

    /// <summary>ALTO rojo con letra blanca, MEDIO amarillo y BAJO verde, como el formato.</summary>
    private static void NivelDeRiesgo(IXLCell celda, string? nivel)
    {
        var texto = nivel?.ToUpperInvariant();
        celda.SetValue(texto ?? string.Empty);
        var (fondo, letra) = texto switch
        {
            "ALTO" => (XLColor.FromHtml("#FF0000"), XLColor.White),
            "MEDIO" => (XLColor.FromHtml("#FFFF00"), XLColor.Black),
            "BAJO" => (XLColor.FromHtml("#92D050"), XLColor.Black),
            _ => ((XLColor?)null, (XLColor?)null),
        };
        if (fondo is null) return;
        celda.Style.Fill.BackgroundColor = fondo;
        celda.Style.Font.FontColor = letra;
    }

    /// <summary>CERRADO verde, ABIERTO amarillo y VENCIDO rojo con letra blanca, como fondo de la celda.</summary>
    private static void EstadoDelHallazgo(IXLCell celda, string estado)
    {
        celda.SetValue(estado.ToUpperInvariant());
        var (fondo, letra) = estado switch
        {
            EstadosHallazgo.Vencido => (XLColor.FromHtml("#FF0000"), XLColor.White),
            Models.Valores.Cerrado => (XLColor.FromHtml("#92D050"), XLColor.Black),
            _ => (XLColor.FromHtml("#FFFF00"), XLColor.Black),
        };
        celda.Style.Fill.BackgroundColor = fondo;
        celda.Style.Font.FontColor = letra;
        celda.Style.Font.Bold = true;
    }

    /// <summary>Filas para el tercer responsable en adelante, debajo de la 12, alargando las celdas de la derecha.</summary>
    private static void AgregarFilasDeResponsables(IXLWorksheet hoja, int cantidad)
    {
        var fin = UltimaFilaResponsables + cantidad;
        hoja.Row(UltimaFilaResponsables).InsertRowsBelow(cantidad);
        foreach (var columnas in new[] { "J{0}:L{1}", "T{0}:T{1}", "U{0}:U{1}" })
        {
            var anterior = hoja.Range(string.Format(Cultura, columnas, FilaResponsable1, UltimaFilaResponsables));
            anterior.Unmerge();
            hoja.Range(string.Format(Cultura, columnas, FilaResponsable1, fin)).Merge();
        }
        var tipo = hoja.Range($"M{UltimaFilaResponsables + 1}:S{fin}");
        tipo.Merge();
        for (var fila = UltimaFilaResponsables + 1; fila <= fin; fila++)
        {
            hoja.Row(fila).Height = AltoFilaResponsable;
            foreach (var rango in new[] { $"A{fila}:E{fila}", $"F{fila}:I{fila}" })
                Bordes(hoja.Range(rango).Merge());
            var nombre = hoja.Cell($"A{fila}").Style;
            nombre.Font.Bold = false;
            nombre.Fill.BackgroundColor = XLColor.NoColor;
        }
        foreach (var rango in new[] { $"J{FilaResponsable1}:L{fin}", $"M{UltimaFilaResponsables + 1}:S{fin}",
                     $"T{FilaResponsable1}:T{fin}", $"U{FilaResponsable1}:U{fin}" })
            Bordes(hoja.Range(rango));
    }

    /// <summary>Copia la fila de hallazgo de la plantilla (formato y celdas combinadas) las veces necesarias.</summary>
    private static void AgregarFilasDeHallazgos(IXLWorksheet hoja, int filaModelo, int cantidad)
    {
        hoja.Row(filaModelo).InsertRowsBelow(cantidad);
        var modelo = hoja.Range($"A{filaModelo}:U{filaModelo}");
        for (var k = 1; k <= cantidad; k++)
        {
            var fila = filaModelo + k;
            hoja.Row(fila).Height = AltoFilaHallazgo;
            modelo.CopyTo(hoja.Cell($"A{fila}"));
            foreach (var rango in new[] { "C{0}:E{0}", "F{0}:H{0}", "J{0}:K{0}", "L{0}:M{0}", "N{0}:O{0}", "P{0}:S{0}" })
            {
                var r = hoja.Range(string.Format(Cultura, rango, fila));
                if (!r.IsMerged()) r.Merge();
            }
        }
    }

    private static void Bordes(IXLRange rango)
    {
        rango.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        rango.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        rango.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        rango.Style.Alignment.WrapText = true;
    }

    /// <summary>Inserta la imagen (ruta o data URL) centrada y a escala en el rango. Si no se puede, se omite.</summary>
    internal static async Task InsertarImagenAsync(IXLWorksheet hoja, string celdas, string? valor, FotoStorage fotos, ILogger log,
        string origen, CancellationToken ct)
    {
        var bytes = await fotos.LeerImagenAsync(valor, ct);
        if (bytes is null)
        {
            if (!string.IsNullOrWhiteSpace(valor))
                log.LogWarning("Plantilla {Id}: imagen no disponible para {Rango}", origen, celdas);
            return;
        }
        try
        {
            var rango = hoja.Range(celdas);
            var ancho = rango.Columns().Sum(c => AnchoEnPixeles(c.WorksheetColumn().Width)) - 2 * Margen;
            var alto = rango.Rows().Sum(f => f.WorksheetRow().Height) * 96 / 72 - 2 * Margen;
            using var flujo = new MemoryStream(bytes);
            var foto = hoja.AddPicture(flujo);
            if (foto.OriginalWidth <= 0 || foto.OriginalHeight <= 0)
            {
                hoja.Pictures.Delete(foto);
                return;
            }
            var escala = Math.Min(ancho / foto.OriginalWidth, alto / foto.OriginalHeight);
            var dx = Margen + (int)Math.Max(0, (ancho - foto.OriginalWidth * escala) / 2);
            var dy = Margen + (int)Math.Max(0, (alto - foto.OriginalHeight * escala) / 2);
            foto.MoveTo(rango.FirstCell(), dx, dy).Scale(escala);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // Por ejemplo WebP, que Excel no admite.
            log.LogWarning("Plantilla {Id}: no se pudo insertar la imagen de {Rango}: {Error}", origen, celdas, e.Message);
        }
    }

    /// <summary>
    /// La plantilla se imprime en A4 horizontal a escala fija (no "ajustar a página": con eso la escala
    /// depende de la impresora y Excel ignora los saltos manuales). Si la causa, las conclusiones y el
    /// responsable del registro no caben enteros en la página donde empiezan, pasan juntos a la siguiente
    /// (si no, la firma del registro puede quedar sola en otra hoja).
    /// </summary>
    private static void SaltoAntesDelCierre(IXLWorksheet hoja, int primeraFila, int ultimaFila)
    {
        const double AltoA4 = 595; // puntos, horizontal
        if (hoja.PageSetup.Scale <= 0) return;
        var margenes = hoja.PageSetup.Margins;
        var altoUtil = AltoA4 - (margenes.Top + margenes.Bottom) * 72;
        var escala = hoja.PageSetup.Scale / 100.0;

        double Alto(int fila) => hoja.Row(fila).Height * escala;
        var bloque = Enumerable.Range(primeraFila, ultimaFila - primeraFila + 1).Sum(Alto);
        if (bloque > altoUtil) return; // no cabe ni en una página entera: que Excel decida

        var usado = 0.0;
        for (var fila = 1; fila < primeraFila; fila++)
        {
            usado += Alto(fila);
            if (usado > altoUtil) usado = Alto(fila); // Excel pasa esta fila a la página siguiente
        }
        if (usado + bloque > altoUtil) hoja.PageSetup.AddHorizontalPageBreak(primeraFila - 1);
    }

    /// <summary>
    /// Ancho de columna a píxeles a 96 ppp. ClosedXML da el ancho sin el margen de la celda
    /// (5 px), en caracteres de 7 px.
    /// </summary>
    private static double AnchoEnPixeles(double ancho) => Math.Truncate(ancho * 7 + 5);

    /// <summary>Siempre como texto: un "=..." recibido de un dispositivo nunca se vuelve fórmula.</summary>
    private static void Texto(IXLWorksheet hoja, string celda, string? valor) =>
        hoja.Cell(celda).SetValue(valor ?? string.Empty);

    private static void Numero(IXLWorksheet hoja, string celda, int valor) => hoja.Cell(celda).SetValue(valor);
}

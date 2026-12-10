using System.Globalization;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;
using Dibujo = DocumentFormat.OpenXml.Drawing;
using Hojas = DocumentFormat.OpenXml.Spreadsheet;
using Xdr = DocumentFormat.OpenXml.Drawing.Spreadsheet;

namespace Insst.Api.Services;

/// <summary>
/// Formato SIG-FR-055 «Inspección de botiquín» (versión 03): una hoja por botiquín y semestre, más
/// INSUMOS e INVENTARIO. Fijos y portátiles (movilidades) tienen cada uno su plantilla.
///
/// Las columnas de insumos salen del catálogo; si hay más que en la plantilla se agregan columnas.
/// Todo texto se guarda como texto: un «=...» recibido de un dispositivo nunca se vuelve fórmula.
/// </summary>
public class ExcelBotiquines(AppDbContext db, FotoStorage fotos, ILogger<ExcelBotiquines> log)
{
    /// <summary>Dónde está cada dato en una hoja de la plantilla. Columnas desde 1.</summary>
    private sealed record Diseno(int Insumos, int Conforme, int Fecha, bool FechaConEtiqueta);

    private const int PrimerInsumo = 4; // D
    private const string FinSemestre1 = " ENE-JUN", FinSemestre2 = " JUL-DIC";
    private static readonly CultureInfo Cultura = CultureInfo.InvariantCulture;
    private static readonly string[] Meses =
        ["ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO", "JULIO", "AGOSTO", "SETIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE"];

    private static Diseno DisenoDe(string tipo, int semestre) => (tipo, semestre) switch
    {
        (ValoresBotiquin.Fijo, _) => new(17, 21, 15, true),       // D..T, U, O
        (_, 1) => new(10, 15, 14, false),                          // D..M, O, N (sin etiqueta «Fecha:»)
        _ => new(10, 16, 15, true),                                // D..M, P, O
    };

    /// <summary>Columna del formato: un insumo del catálogo o uno que solo está en inspecciones antiguas.</summary>
    private sealed record Columna(long? InsumoId, string Nombre, string Minimo)
    {
        public bool Es(BotiquinInspeccionItem x) => InsumoId is not null && x.InsumoId is not null
            ? x.InsumoId == InsumoId
            : string.Equals(x.NombreInsumo, Nombre, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Null si no hay ningún botiquín que mostrar.</summary>
    public async Task<(byte[] Contenido, string Nombre)?> GenerarAsync(string tipo, int anio, int? semestre, long? botiquinId, CancellationToken ct)
    {
        var botiquines = await db.Botiquines.AsNoTracking().Include(b => b.Fundo).Include(b => b.Area)
            .Where(b => b.Tipo == tipo && (botiquinId != null ? b.Id == botiquinId
                : b.Activo || db.BotiquinInspecciones.Any(i => i.BotiquinId == b.Id && i.Anio == anio)))
            .OrderBy(b => b.Codigo).ToListAsync(ct);
        if (botiquines.Count == 0) return null;

        var ids = botiquines.Select(b => b.Id).ToList();
        var inspecciones = await db.BotiquinInspecciones.AsNoTracking().Include(i => i.Items)
            .Where(i => i.Anio == anio && ids.Contains(i.BotiquinId)).ToListAsync(ct);
        var catalogo = await db.BotiquinInsumos.AsNoTracking().Where(i => i.Tipo == tipo && i.Activo)
            .OrderBy(i => i.Orden).ThenBy(i => i.Id).ToListAsync(ct);
        var columnas = catalogo.Select(i => new Columna(i.Id, i.Nombre, Minimo(i.Minimo, i.Unidad, i.Presentacion))).ToList();
        // Insumos que ya no están en el catálogo pero sí en alguna inspección del año.
        foreach (var x in inspecciones.SelectMany(i => i.Items).OrderBy(x => x.Orden))
            if (!columnas.Any(c => c.Es(x)))
                columnas.Add(new Columna(x.InsumoId, x.NombreInsumo, Minimo(x.Minimo, x.Unidad, x.Presentacion)));

        var recurso = $"sig-fr-055-{tipo}.xlsx";
        using var plantilla = typeof(ExcelBotiquines).Assembly.GetManifestResourceStream(recurso)
            ?? throw new InvalidOperationException($"Falta el recurso {recurso}");
        using var libro = new XLWorkbook(plantilla);
        var modelos = new[] { libro.Worksheet(1), libro.Worksheet(2) };
        for (var s = 1; s <= 2; s++) Preparar(modelos[s - 1], DisenoDe(tipo, s), columnas);

        var nombres = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "INSUMOS", "INVENTARIO" };
        foreach (var b in botiquines)
            foreach (var s in semestre is { } unico ? [unico] : new[] { 1, 2 })
            {
                var hoja = modelos[s - 1].CopyTo(NombreHoja(b.Codigo, s, nombres));
                await LlenarAsync(hoja, DisenoDe(tipo, s), b, s, columnas,
                    inspecciones.Where(i => i.BotiquinId == b.Id).ToList(), ct);
            }
        foreach (var m in modelos) m.Delete();
        Insumos(libro.AddWorksheet("INSUMOS"), tipo, columnas);
        Inventario(libro.AddWorksheet("INVENTARIO"), tipo, anio, botiquines, inspecciones);
        libro.Worksheet(1).SetTabActive();

        using var salida = new MemoryStream();
        libro.SaveAs(salida);
        plantilla.Position = 0;
        RestaurarLogo(plantilla, salida);
        var que = botiquinId is not null ? botiquines[0].Codigo : tipo == ValoresBotiquin.Fijo ? "Fijos" : "Movilidades";
        var nombre = $"SIG-FR-055_{que}_{anio}{(semestre is null ? "" : $"-{semestre}")}.xlsx";
        var invalidos = Path.GetInvalidFileNameChars();
        return (salida.ToArray(), string.Concat(nombre.Select(c => invalidos.Contains(c) ? '_' : c)));
    }

    /// <summary>
    /// ClosedXML pierde el recorte de las imágenes y redondea su tamaño: el logo saldría con sus márgenes
    /// en blanco, más chico y deformado. Se le devuelven el recorte y el tamaño que tiene en la plantilla.
    /// </summary>
    private static void RestaurarLogo(Stream plantilla, Stream salida)
    {
        using var origen = SpreadsheetDocument.Open(plantilla, false);
        using var destino = SpreadsheetDocument.Open(salida, true);
        var logos = Imagenes(origen).GroupBy(x => x.Hoja).Select(g => g.First().Imagen).ToList();
        foreach (var (hoja, imagen) in Imagenes(destino))
        {
            var k = hoja.EndsWith(FinSemestre1, StringComparison.Ordinal) ? 0 : hoja.EndsWith(FinSemestre2, StringComparison.Ordinal) ? 1 : -1;
            if (k < 0 || k >= logos.Count || NombreImagen(imagen) != NombreImagen(logos[k])) continue;
            if (logos[k].BlipFill?.GetFirstChild<Dibujo.SourceRectangle>() is { } recorte)
            {
                imagen.BlipFill!.RemoveAllChildren<Dibujo.SourceRectangle>();
                imagen.BlipFill.InsertAfter(recorte.CloneNode(true), imagen.BlipFill.Blip);
            }
            if (logos[k].ShapeProperties?.Transform2D?.Extents is { } t)
            {
                if (imagen.ShapeProperties?.Transform2D?.Extents is { } e) (e.Cx, e.Cy) = (t.Cx, t.Cy);
                if (imagen.Parent is Xdr.OneCellAnchor { Extent: { } x }) (x.Cx, x.Cy) = (t.Cx, t.Cy);
            }
        }

        static string? NombreImagen(Xdr.Picture p) => p.NonVisualPictureProperties?.NonVisualDrawingProperties?.Name?.Value;

        static List<(string Hoja, Xdr.Picture Imagen)> Imagenes(SpreadsheetDocument doc) =>
        [
            .. from hoja in doc.WorkbookPart!.Workbook!.Descendants<Hojas.Sheet>()
               let dibujo = (doc.WorkbookPart.GetPartById(hoja.Id!.Value!) as WorksheetPart)?.DrawingsPart?.WorksheetDrawing
               where dibujo is not null
               from imagen in dibujo.Descendants<Xdr.Picture>()
               select (hoja.Name!.Value!, imagen),
        ];
    }

    private static string Minimo(int minimo, string unidad, string? presentacion) =>
        $"{minimo} {unidad}" + (string.IsNullOrWhiteSpace(presentacion) ? "" : $"\n({presentacion})");

    /// <summary>Columnas de más respecto a la plantilla.</summary>
    private static int Extra(Diseno d, List<Columna> columnas) => Math.Max(0, columnas.Count - d.Insumos);

    private static int FilaCantidad(int bloque) => 11 + 4 * bloque;

    /// <summary>Pone los insumos del catálogo en los títulos de cada mes, agregando columnas si hacen falta.</summary>
    private static void Preparar(IXLWorksheet hoja, Diseno d, List<Columna> columnas)
    {
        var extra = Extra(d, columnas);
        if (extra > 0)
        {
            // Antes del último insumo: así las celdas combinadas que lo abarcan se alargan solas.
            var ultimo = PrimerInsumo + d.Insumos - 1;
            hoja.Column(ultimo).InsertColumnsBefore(extra);
            for (var c = ultimo; c < ultimo + extra; c++)
            {
                hoja.Column(c).Width = hoja.Column(ultimo - 1).Width;
                for (var fila = 9; fila <= 33; fila++)
                    hoja.Cell(fila, c).Style = hoja.Cell(fila, ultimo - 1).Style;
            }
            // En portátiles las columnas nuevas quedan junto a la nota «Si el tipo es portátil…» (J5:L6): se alarga.
            if (ultimo == 13)
            {
                hoja.Range("J5:L6").Unmerge();
                hoja.Range(5, 10, 6, 12 + extra).Merge();
            }
            hoja.PageSetup.PrintAreas.Clear();
            hoja.PageSetup.PrintAreas.Add(1, 2, 33, d.Conforme + extra);
        }
        for (var k = 0; k < d.Insumos + extra; k++)
        {
            var columna = k < columnas.Count ? columnas[k] : null;
            for (var bloque = 0; bloque < 6; bloque++)
            {
                var titulo = hoja.Cell(bloque == 0 ? 9 : 10 + 4 * bloque, PrimerInsumo + k);
                titulo.SetValue(columna?.Nombre.ToUpperInvariant() ?? "");
                titulo.Style.Alignment.WrapText = true;
            }
            hoja.Cell(10, PrimerInsumo + k).SetValue(columna?.Minimo ?? "");
        }
    }

    private async Task LlenarAsync(IXLWorksheet hoja, Diseno d, Botiquin b, int semestre, List<Columna> columnas,
        List<BotiquinInspeccion> inspecciones, CancellationToken ct)
    {
        var extra = Extra(d, columnas);
        var conforme = d.Conforme + extra;
        // La fecha está después del último insumo original solo si la columna insertada quedó antes.
        var fecha = d.Fecha >= PrimerInsumo + d.Insumos - 1 ? d.Fecha + extra : d.Fecha;

        var fijo = b.Tipo == ValoresBotiquin.Fijo;
        Dato(hoja.Cell("B6"), fijo ? BotiquinMapa.Descripcion(b)
            : string.Join(" · ", new[] { b.Fundo?.Nombre, b.Area?.Name }.Where(t => !string.IsNullOrWhiteSpace(t))));
        Dato(hoja.Cell(fijo ? "F6" : "G6"), "X");
        Dato(hoja.Cell("H6"), b.Codigo);
        if (!fijo)
        {
            // En la plantilla de portátiles M es también el último insumo: se corre con las columnas agregadas.
            Dato(hoja.Cell(6, 13 + extra), string.Join(" ", new[] { b.TipoVehiculo, b.Marca }.Where(t => !string.IsNullOrWhiteSpace(t))));
            Dato(hoja.Cell(6, conforme), b.Placa);
        }

        for (var bloque = 0; bloque < 6; bloque++)
        {
            var i = inspecciones.FirstOrDefault(x => x.Mes == bloque + 1 + (semestre - 1) * 6);
            if (i is null) continue;
            var fila = FilaCantidad(bloque);
            for (var k = 0; k < columnas.Count; k++)
            {
                var x = i.Items.FirstOrDefault(columnas[k].Es);
                if (x is null) continue;
                var cantidad = hoja.Cell(fila, PrimerInsumo + k);
                cantidad.SetValue(x.Cantidad);
                cantidad.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                var vence = hoja.Cell(fila + 1, PrimerInsumo + k);
                Dato(vence, x.FechaVencimiento?.ToString("dd/MM/yyyy", Cultura) ?? "-");
                if (!x.Cumple) Resaltar(cantidad);
                if (x.Vencido) Resaltar(vence);
            }
            var resultado = hoja.Cell(fila, conforme);
            Dato(resultado, (i.Conforme ? "SÍ" : "NO") + (string.IsNullOrWhiteSpace(i.Observaciones) ? "" : "\n" + i.Observaciones.Trim()));
            resultado.Style.Font.Bold = true;
            // Observaciones largas: se reduce la letra para que entren en la celda.
            if (i.Observaciones?.Length > 60) resultado.Style.Font.FontSize = i.Observaciones.Length > 200 ? 8 : 10;
            if (!i.Conforme) resultado.Style.Font.FontColor = XLColor.FromHtml("#C00000");
            Dato(hoja.Cell(fila + 2, 4), i.InspeccionadoPor);
            var dia = EstadosHallazgo.Lima(i.FechaInspeccion).ToString("dd/MM/yyyy", Cultura);
            Dato(hoja.Cell(fila + 2, fecha), d.FechaConEtiqueta ? dia : "Fecha: " + dia);
            if (!string.IsNullOrWhiteSpace(i.Firma))
                await PlantillaExcel.InsertarImagenAsync(hoja, $"L{fila + 2}:M{fila + 2}", i.Firma, fotos, log, $"botiquín {i.Id}", ct);
        }
    }

    private static void Dato(IXLCell celda, string? texto)
    {
        celda.SetValue(texto ?? "");
        celda.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        celda.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        celda.Style.Alignment.WrapText = true;
    }

    /// <summary>Bajo el mínimo o vencido.</summary>
    private static void Resaltar(IXLCell celda)
    {
        celda.Style.Font.FontColor = XLColor.FromHtml("#C00000");
        celda.Style.Font.Bold = true;
        celda.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFC7CE");
    }

    /// <summary>Excel no admite : \ / ? * [ ] ni más de 31 caracteres, ni nombres repetidos.</summary>
    private static string NombreHoja(string codigo, int semestre, HashSet<string> usados)
    {
        var sufijo = semestre == 1 ? FinSemestre1 : FinSemestre2;
        var limpio = string.Concat(codigo.Select(c => ":\\/?*[]'".Contains(c) ? '-' : c));
        var nombre = limpio[..Math.Min(limpio.Length, 31 - sufijo.Length)] + sufijo;
        for (var n = 2; !usados.Add(nombre); n++)
            nombre = limpio[..Math.Min(limpio.Length, 26 - sufijo.Length)] + $" ({n})" + sufijo;
        return nombre;
    }

    private static void Insumos(IXLWorksheet hoja, string tipo, List<Columna> columnas)
    {
        Titulo(hoja, $"LISTA DE INSUMOS - BOTIQUÍN {(tipo == ValoresBotiquin.Fijo ? "FIJO" : "PORTÁTIL")}", ["INSUMO", "CANTIDAD MÍNIMA"]);
        for (var k = 0; k < columnas.Count; k++)
        {
            hoja.Cell(4 + k, 2).SetValue(columnas[k].Nombre.ToUpperInvariant());
            hoja.Cell(4 + k, 3).SetValue(columnas[k].Minimo.Replace('\n', ' '));
        }
        hoja.Column(2).Width = 45;
        hoja.Column(3).Width = 34;
        Cuadro(hoja, 3 + columnas.Count, 3);
    }

    /// <summary>Todos los botiquines con el resultado de cada mes: SÍ conforme, NO conforme o vacío.</summary>
    private static void Inventario(IXLWorksheet hoja, string tipo, int anio, List<Botiquin> botiquines, List<BotiquinInspeccion> inspecciones)
    {
        var datos = tipo == ValoresBotiquin.Fijo
            ? new (string Titulo, Func<Botiquin, string?> Valor)[]
                { ("CÓDIGO", b => b.Codigo), ("SEDE", b => b.Fundo?.Nombre), ("UBICACIÓN", b => b.Ubicacion ?? b.Area?.Name) }
            : [("CÓDIGO", b => b.Codigo), ("PLACA", b => b.Placa), ("TIPO DE VEHÍCULO", b => b.TipoVehiculo), ("MARCA", b => b.Marca)];
        Titulo(hoja, $"INVENTARIO DE BOTIQUINES {(tipo == ValoresBotiquin.Fijo ? "FIJOS" : "PORTÁTILES")} - INSPECCIONES {anio}",
            [.. datos.Select(x => x.Titulo), .. Meses.Select(m => m[..3])]);
        for (var k = 0; k < botiquines.Count; k++)
        {
            var b = botiquines[k];
            for (var c = 0; c < datos.Length; c++) hoja.Cell(4 + k, 2 + c).SetValue(datos[c].Valor(b) ?? "");
            foreach (var i in inspecciones.Where(i => i.BotiquinId == b.Id))
            {
                var celda = hoja.Cell(4 + k, 1 + datos.Length + i.Mes);
                celda.SetValue(i.Conforme ? "SÍ" : "NO");
                celda.Style.Fill.BackgroundColor = XLColor.FromHtml(i.Conforme ? "#C6EFCE" : "#FFC7CE");
            }
        }
        var ultima = 1 + datos.Length + 12;
        for (var c = 2; c < 2 + datos.Length; c++) hoja.Column(c).Width = 24;
        for (var c = 2 + datos.Length; c <= ultima; c++)
        {
            hoja.Column(c).Width = 7;
            hoja.Column(c).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }
        hoja.Cell(5 + botiquines.Count, 2).SetValue("SÍ: conforme · NO: no conforme · vacío: sin inspección");
        Cuadro(hoja, 3 + botiquines.Count, ultima);
        hoja.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        hoja.PageSetup.FitToPages(1, 0);
    }

    private static void Titulo(IXLWorksheet hoja, string titulo, string[] columnas)
    {
        hoja.Column(1).Width = 3;
        hoja.Cell("B1").SetValue(titulo).Style.Font.SetBold().Font.SetFontSize(14);
        for (var c = 0; c < columnas.Length; c++) hoja.Cell(3, 2 + c).SetValue(columnas[c]);
        var fila = hoja.Range(3, 2, 3, 1 + columnas.Length).Style;
        fila.Font.Bold = true;
        fila.Fill.BackgroundColor = XLColor.FromHtml("#D9D9D9");
        fila.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
    }

    private static void Cuadro(IXLWorksheet hoja, int ultimaFila, int ultimaColumna)
    {
        var borde = hoja.Range(3, 2, ultimaFila, ultimaColumna).Style.Border;
        borde.OutsideBorder = XLBorderStyleValues.Thin;
        borde.InsideBorder = XLBorderStyleValues.Thin;
    }
}

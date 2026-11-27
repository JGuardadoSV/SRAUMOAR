using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using iText.Kernel.Pdf;
using iText.Layout.Element;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using SRAUMOAR.Entidades.Colecturia;
using SRAUMOAR.Modelos;
using Newtonsoft.Json;
using iText.Kernel.Pdf;
using iText.Layout.Element;
using iText.Layout;
using SRAUMOAR.Entidades.Alumnos;
using Newtonsoft.Json.Linq;
using OfficeOpenXml;
using System.IO;
using iText.Layout.Properties;
using iText.Kernel.Colors;
using iText.Layout.Borders;
using System.Globalization;
using SRAUMOAR.Servicios;
using SRAUMOAR.Servicios.FacturacionElectronica;
using SRAUMOAR.Modelos.FacturacionElectronica;

namespace SRAUMOAR.Pages.facturas
{
    [Authorize(Roles = "Administrador,Administracion,Contabilidad")]
    public class IndexModel : PageModel
    {
        private readonly SRAUMOAR.Modelos.Contexto _context;
        private readonly IDteEmailQueueService _emailQueue;
        private readonly IDteJsonFactory _jsonFactory;
        private readonly IDtePdfService _pdfService;
        private readonly IConfiguracionFeService _configuracionFe;
        
        public IndexModel(
            SRAUMOAR.Modelos.Contexto context,
            IDteEmailQueueService emailQueue,
            IDteJsonFactory jsonFactory,
            IDtePdfService pdfService,
            IConfiguracionFeService configuracionFe)
        {
            _context = context;
            _emailQueue = emailQueue;
            _jsonFactory = jsonFactory;
            _pdfService = pdfService;
            _configuracionFe = configuracionFe;
        }

        public IList<Factura> Factura { get;set; } = default!;
        public HashSet<int> FacturasRetornoAgotado { get; } = [];
        public HashSet<int> FacturasConRetornosActivos { get; } = [];

        // Propiedad para almacenar correos de receptores
        public Dictionary<int, string> CorreosReceptores { get; set; } = new Dictionary<int, string>();

        [BindProperty(SupportsGet = true)]
        public DateTime? FechaInicio { get; set; } = DateTime.Today;

        [BindProperty(SupportsGet = true)]
        public DateTime? FechaFin { get; set; } = DateTime.Today;

        [BindProperty(SupportsGet = true)]
        public string? EstadoFiltro { get; set; }

        [BindProperty(SupportsGet = true)]
        public string AmbienteFiltro { get; set; } = string.Empty;

        [BindProperty(SupportsGet = true)]
        public int PaginaActual { get; set; } = 1;

        public int TotalPaginas { get; set; }
        public int TotalRegistros { get; set; }
        public int TotalActivas { get; set; }
        public int TotalAnuladas { get; set; }
        public int RegistrosPorPagina { get; set; } = 20;

        public async Task OnGetAsync(CancellationToken cancellationToken)
        {
            if (!Request.Query.ContainsKey(nameof(AmbienteFiltro)))
            {
                var configuracionActiva = await _configuracionFe.ObtenerActivaAsync(cancellationToken);
                AmbienteFiltro = configuracionActiva.Entidad.AmbienteFiscal;
            }

            var query = await ObtenerConsultaFiltradaAsync();
            TotalRegistros = await query.CountAsync();
            TotalActivas = await query.CountAsync(f => !f.Anulada);
            TotalAnuladas = await query.CountAsync(f => f.Anulada);
            TotalPaginas = (int)Math.Ceiling((double)TotalRegistros / RegistrosPorPagina);
            PaginaActual = Math.Clamp(PaginaActual, 1, Math.Max(1, TotalPaginas));
            Factura = await query.OrderByDescending(f => f.Fecha).ThenByDescending(f => f.FacturaId)
                .Skip((PaginaActual - 1) * RegistrosPorPagina).Take(RegistrosPorPagina).ToListAsync();

            var idsPagina = Factura.Select(x => x.FacturaId).ToArray();
            if (idsPagina.Length > 0)
            {
                var originalesConRetorno = await _context.Facturas.AsNoTracking()
                    .Where(x => x.FacturaOriginalId.HasValue && idsPagina.Contains(x.FacturaOriginalId.Value)
                        && x.TipoDteCodigo == DteTipos.EventoRetorno && !x.Anulada && x.EstadoTransmision != DteEstados.Rechazado)
                    .Select(x => x.FacturaOriginalId!.Value)
                    .Distinct()
                    .ToListAsync();
                FacturasConRetornosActivos.UnionWith(originalesConRetorno);
            }

            var idsOriginales = Factura.Where(EsElegibleParaEret).Select(x => x.FacturaId).ToArray();
            if (idsOriginales.Length > 0)
            {
                var reservadas = await _context.DteRetornoDetalles.AsNoTracking()
                    .Where(x => x.Factura.FacturaOriginalId.HasValue && idsOriginales.Contains(x.Factura.FacturaOriginalId.Value) && !x.Factura.Anulada
                        && x.Factura.EstadoTransmision != DteEstados.Rechazado)
                    .GroupBy(x => new { FacturaOriginalId = x.Factura.FacturaOriginalId!.Value, x.NumeroItemOriginal })
                    .Select(x => new { x.Key.FacturaOriginalId, x.Key.NumeroItemOriginal, Cantidad = x.Sum(y => y.CantidadRetornada) })
                    .ToListAsync();
                foreach (var original in Factura.Where(x => idsOriginales.Contains(x.FacturaId) && !string.IsNullOrWhiteSpace(x.JsonDte)))
                {
                    try
                    {
                        var cuerpo = JObject.Parse(original.JsonDte!)["cuerpoDocumento"] as JArray;
                        if (cuerpo is not null && cuerpo.OfType<JObject>().All(item =>
                        {
                            var numero = item.Value<int?>("numItem") ?? 0;
                            var cantidad = item.Value<decimal?>("cantidad") ?? 0m;
                            return reservadas.Where(x => x.FacturaOriginalId == original.FacturaId && x.NumeroItemOriginal == numero).Sum(x => x.Cantidad) >= cantidad;
                        })) FacturasRetornoAgotado.Add(original.FacturaId);
                    }
                    catch (Newtonsoft.Json.JsonException) { FacturasRetornoAgotado.Add(original.FacturaId); }
                }
            }

            // Extraer correos de receptores del JSON
            CorreosReceptores.Clear();
            foreach (var factura in Factura)
            {
                if (!string.IsNullOrEmpty(factura.JsonDte))
                {
                    try
                    {
                        var jsonObj = JObject.Parse(factura.JsonDte);
                        var correo = ExtraerCorreoReceptor(factura, jsonObj);
                        if (!string.IsNullOrEmpty(correo))
                        {
                            CorreosReceptores[factura.FacturaId] = correo;
                        }
                    }
                    catch
                    {
                        // Si hay error al parsear el JSON, continuar sin el correo
                    }
                }
            }
        }

        // Método para obtener todas las facturas filtradas (sin paginación)
        private async Task<List<Factura>> ObtenerFacturasFiltradasAsync()
            => await (await ObtenerConsultaFiltradaAsync()).OrderByDescending(f => f.Fecha).ThenByDescending(f => f.FacturaId).ToListAsync();

        private async Task<IQueryable<Factura>> ObtenerConsultaFiltradaAsync()
        {
            AmbienteFiltro = ConfiguracionFeService.NormalizarAmbiente(AmbienteFiltro);
            var query = _context.Facturas.AsNoTracking()
                .Where(f => f.AmbienteFiscal == AmbienteFiltro || f.AmbienteFiscal == null || f.AmbienteFiscal == "");

            if (FechaInicio.HasValue)
            {
                query = query.Where(f => f.Fecha >= FechaInicio.Value);
            }

            if (FechaFin.HasValue)
            {
                query = query.Where(f => f.Fecha <= FechaFin.Value.AddDays(1).AddSeconds(-1));
            }

            if (!string.IsNullOrEmpty(EstadoFiltro))
            {
                switch (EstadoFiltro.ToLower())
                {
                    case "activa":
                        query = query.Where(f => !f.Anulada);
                        break;
                    case "anulada":
                        query = query.Where(f => f.Anulada);
                        break;
                }
            }

            // Solo los históricos sin ambiente requieren leer el JSON. La paginación de los
            // documentos actuales permanece en SQL; no cargar todos los DTE de cada página.
            var historicas = await query.Where(f => f.AmbienteFiscal == null || f.AmbienteFiscal == "")
                .Select(f => new Factura { FacturaId = f.FacturaId, JsonDte = f.JsonDte }).ToListAsync();
            var idsHistoricos = historicas.Where(f => DteReporteReglas.Ambiente(f) == AmbienteFiltro)
                .Select(f => f.FacturaId).ToArray();
            return query.Where(f => f.AmbienteFiscal == AmbienteFiltro || idsHistoricos.Contains(f.FacturaId));
        }

        // Método para obtener el texto del tipo DTE
        private string ObtenerTipoDTETexto(int tipoDTE)
        {
            return tipoDTE switch
            {
                1 => "CF",
                3 => "CCF",
                5 => "NC",
                6 => "ND",
                14 => "SE",
                15 => "DON",
                18 => "ERET",
                _ => tipoDTE.ToString()
            };
        }

        public bool EsElegibleParaEret(Factura factura)
        {
            var tipo = factura.TipoDteCodigo ?? factura.TipoDTE.ToString("00", CultureInfo.InvariantCulture);
            return tipo is DteTipos.Factura or "11" or DteTipos.SujetoExcluido;
        }

        public bool PuedeAnular(Factura factura)
            => !factura.Anulada
                && DteEstadoFiscal.EsAceptado(factura)
                && !string.IsNullOrWhiteSpace(factura.SelloRecepcion)
                && !FacturasConRetornosActivos.Contains(factura.FacturaId);

        private static string ExtraerCorreoReceptor(Factura factura, JObject json)
        {
            var esEret = factura.TipoDteCodigo == DteTipos.EventoRetorno || factura.TipoDTE == 18;
            var persona = esEret ? json["documento"] as JObject : json["receptor"] as JObject;
            return persona?.Value<string>("correo")
                ?? factura.CorreoReceptor
                ?? string.Empty;
        }

        public IActionResult OnGetGenerarPDFSinDatos()
        {
            using var memoryStream = new MemoryStream();
            var writer = new PdfWriter(memoryStream);
            var pdf = new PdfDocument(writer);
            var document = new Document(pdf);

            document.Add(new Paragraph("Aviso")
                .SetFontSize(18)
                .SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER));

            document.Add(new Paragraph("No hay datos disponibles para generar el PDF.")
                .SetFontSize(12)
                .SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER));

            document.Close();
            Response.Headers["Content-Disposition"] = "inline; filename=SinDatos.pdf";
            return File(memoryStream.ToArray(), "application/pdf");

        }

        public async Task<IActionResult> OnGetGenerarPdfAsync(int id)
        {
            try
            {
                var factura = await _context.Facturas.FirstOrDefaultAsync(x => x.FacturaId == id);
                if (factura is null || string.IsNullOrWhiteSpace(factura.JsonDte))
                    return OnGetGenerarPDFSinDatos();

                var root = JObject.Parse(factura.JsonDte);
                var tipoEntrada = factura.TipoDteCodigo
                    ?? root["identificacion"]?.Value<string>("tipoDte")
                    ?? root["identificacion"]?.Value<string>("tipoEvento")
                    ?? factura.TipoDTE.ToString();
                var tipo = _jsonFactory.ObtenerTipoCanonico(tipoEntrada);
                return File(_pdfService.Generar(tipo, factura.JsonDte, factura.SelloRecepcion), "application/pdf");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR CLIENT] Excepción: {ex}");
                TempData["Error"] = $"Error: {ex.Message}";
                return RedirectToPage();
            }
        }

        // Método para generar reporte PDF de todas las facturas
        public async Task<IActionResult> OnGetGenerarReportePDFAsync()
        {
            try
            {
                var facturas = await ObtenerFacturasFiltradasAsync();

                if (!facturas.Any())
                {
                    return OnGetGenerarPDFSinDatos();
                }

                using var memoryStream = new MemoryStream();
                var writer = new PdfWriter(memoryStream);
                var pdf = new PdfDocument(writer);
                var document = new Document(pdf);

                // Configurar el documento con márgenes profesionales
                document.SetMargins(30, 30, 30, 30);

                // Encabezado corporativo
                var titulo = new Paragraph("UNIVERSIDAD MONSEÑOR OSCAR ARNULFO ROMERO")
                    .SetFontSize(18)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetFontColor(ColorConstants.DARK_GRAY)
                    .SetMarginBottom(10);
                document.Add(titulo);
                 titulo = new Paragraph("REPORTE DE FACTURAS")
                   .SetFontSize(18)
                   .SetTextAlignment(TextAlignment.CENTER)
                   .SetFontColor(ColorConstants.DARK_GRAY)
                   .SetMarginBottom(10);
                document.Add(titulo);

                // Línea decorativa
                var linea = new Paragraph("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━")
                    .SetFontSize(8)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetFontColor(ColorConstants.GRAY)
                    .SetMarginBottom(15);
                document.Add(linea);

                // Información del filtro con estilo profesional
                var filtroInfo = new Paragraph($"Ambiente: {AmbienteFiltro} | Período de Consulta: {FechaInicio?.ToString("dd/MM/yyyy")} - {FechaFin?.ToString("dd/MM/yyyy")}")
                    .SetFontSize(11)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetFontColor(ColorConstants.DARK_GRAY)
                    .SetMarginBottom(20);
                document.Add(filtroInfo);

                // Crear tabla con bordes profesionales
               // var table = new Table(12).UseAllAvailableWidth();

                // Definir anchos relativos para cada columna (total debe sumar el número deseado)
                // Crear tabla con anchos específicos directamente en el constructor
                var columnWidths = new float[] {
    0.5f,  // ID
    1f,    // Estado
    1.2f,  // Fecha
    1f,    // Tipo DTE
    1f,    // Código Gen.
    1.2f,  // Número Control
    0.5f,    // Sello Recep.
    1f,    // Sello Anul.
    1.5f,  // Total Gravado
    1.5f,  // Total Exento
    1f,    // IVA
    1.5f   // Total a Pagar
};
                var table = new Table(new UnitValue[] {
    UnitValue.CreatePointValue(25),   // ID - 25pt
    UnitValue.CreatePointValue(50),   // Estado - 50pt
    UnitValue.CreatePointValue(60),   // Fecha - 60pt
    UnitValue.CreatePointValue(50),   // Tipo DTE - 50pt
    UnitValue.CreatePointValue(50),   // Código Gen. - 50pt
    UnitValue.CreatePointValue(70),   // Número Control - 70pt
    UnitValue.CreatePointValue(30),   // Sello Recep. - 30pt (muy pequeño)
    UnitValue.CreatePointValue(50),   // Sello Anul. - 50pt
    UnitValue.CreatePointValue(70),   // Total Gravado - 70pt
    UnitValue.CreatePointValue(70),   // Total Exento - 70pt
    UnitValue.CreatePointValue(40),   // IVA - 40pt
    UnitValue.CreatePointValue(70)    // Total a Pagar - 70pt
}).UseAllAvailableWidth();

                // Configurar encabezados con estilo profesional
                var headers = new[] {
    "ID", "Estado", "Fecha", "Tipo DTE", "Código Gen.",
    "Número Control", "Sello Recep.", "Sello Anul.",
    "Total Gravado", "Total Exento", "IVA", "Total a Pagar"
};

                // Agregar encabezados con estilo mejorado
                foreach (var header in headers)
                {
                    var cell = new Cell()
                        .Add(new Paragraph(header)
                            .SetFontSize(8)
                            .SetFontColor(ColorConstants.WHITE))
                        .SetBackgroundColor(new DeviceRgb(70, 70, 70))
                        .SetTextAlignment(TextAlignment.CENTER)
                        .SetPadding(5)
                        .SetBorder(new SolidBorder(ColorConstants.WHITE, 0.5f));
                    table.AddHeaderCell(cell);
                }

                // Agregar datos con estilo alternado
                var isEvenRow = false;
                var i = 0;
                foreach (var factura in facturas)
                {
                        i++;
                    var backgroundColor = isEvenRow ?
                        new DeviceRgb(248, 248, 248) :
                        ColorConstants.WHITE;

                    // Configurar estilo de celda base
                    var cellStyle = new Cell()
                        .SetBackgroundColor(backgroundColor)
                        .SetBorder(new SolidBorder(ColorConstants.LIGHT_GRAY, 0.5f))
                        .SetPadding(3);

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph(i.ToString())
                            .SetFontSize(8)
                            .SetTextAlignment(TextAlignment.CENTER)));

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph(factura.Anulada ? "Anulada" : "Activa")
                            .SetFontSize(8)
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetFontColor(ColorConstants.BLACK)));

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph(factura.Fecha.ToString("dd/MM/yyyy HH:mm"))
                            .SetFontSize(8)
                            .SetTextAlignment(TextAlignment.CENTER)));

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph(ObtenerTipoDTETexto(factura.TipoDTE))
                            .SetFontSize(8)
                            .SetTextAlignment(TextAlignment.CENTER)));

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph(factura.CodigoGeneracion)
                            .SetFontSize(7)
                            .SetTextAlignment(TextAlignment.CENTER)));

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph(factura.NumeroControl)
                            .SetFontSize(7)
                            .SetTextAlignment(TextAlignment.CENTER)));

                    string selloTexto = string.IsNullOrEmpty(factura.SelloRecepcion) ? "-" : factura.SelloRecepcion;
                    if (!string.IsNullOrEmpty(factura.SelloRecepcion) && factura.SelloRecepcion.Length > 20)
                    {
                        // Dividir cada 20 caracteres
                        var lineas = new List<string>();
                        for (int ii = 0; ii < factura.SelloRecepcion.Length; ii += 10)
                        {
                            lineas.Add(factura.SelloRecepcion.Substring(ii, Math.Min(10, factura.SelloRecepcion.Length - ii)));
                        }
                        selloTexto = string.Join("\n", lineas);
                    }

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph(selloTexto)
                            .SetFontSize(6)
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetFontColor(ColorConstants.BLACK)
                            .SetFixedLeading(7)) // Espaciado entre líneas
                        .SetPadding(2));

                    selloTexto = string.IsNullOrEmpty(factura.SelloAnulacion) ? "-" : factura.SelloAnulacion;
                    if (!string.IsNullOrEmpty(factura.SelloAnulacion) && factura.SelloAnulacion.Length > 20)
                    {
                        // Dividir cada 20 caracteres
                        var lineas = new List<string>();
                        for (int ii = 0; ii < factura.SelloAnulacion.Length; ii += 10)
                        {
                            lineas.Add(factura.SelloAnulacion.Substring(ii, Math.Min(10, factura.SelloAnulacion.Length - ii)));
                        }
                        selloTexto = string.Join("\n", lineas);
                    }


                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph(selloTexto)
                            .SetFontSize(6)
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetFontColor(ColorConstants.BLACK)
                            .SetFixedLeading(7)) // Espaciado entre líneas
                        .SetPadding(2));

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph($"${factura.TotalGravado:N2}")
                            .SetFontSize(8)
                            .SetTextAlignment(TextAlignment.RIGHT)));

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph($"${factura.TotalExento:N2}")
                            .SetFontSize(8)
                            .SetTextAlignment(TextAlignment.RIGHT)));

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph($"${factura.TotalIva:N2}")
                            .SetFontSize(8)
                            .SetTextAlignment(TextAlignment.RIGHT)));

                    table.AddCell(cellStyle.Clone(true)
                        .Add(new Paragraph($"${factura.TotalPagar:N2}")
                            .SetFontSize(8)
                            .SetTextAlignment(TextAlignment.RIGHT)
                            .SetFontColor(ColorConstants.BLACK)));

                    isEvenRow = !isEvenRow;
                }

                document.Add(table);

                // Sección de totales con estilo profesional
                var documentosVenta = facturas.Where(f => DteReporteReglas.SignoVenta(f) != 0);
                var totalGravado = documentosVenta.Sum(f => DteReporteReglas.SignoVenta(f) * f.TotalGravado);
                var totalExento = documentosVenta.Sum(f => DteReporteReglas.SignoVenta(f) * f.TotalExento);
                var totalIva = documentosVenta.Sum(f => DteReporteReglas.SignoVenta(f) * f.TotalIva);
                var totalGeneral = documentosVenta.Sum(f => DteReporteReglas.SignoVenta(f) * f.TotalPagar);

                // Espaciado antes de totales
                document.Add(new Paragraph("").SetMarginTop(15));

                // Título de resumen
                var tituloResumen = new Paragraph("RESUMEN DE VENTAS NETAS ACEPTADAS")
                    .SetFontSize(12)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetFontColor(ColorConstants.DARK_GRAY)
                    .SetMarginBottom(10);
                document.Add(tituloResumen);

                // Tabla de totales con estilo profesional
                var totalesTable = new Table(2).UseAllAvailableWidth();
                totalesTable.SetWidth(300);
                totalesTable.SetHorizontalAlignment(HorizontalAlignment.CENTER);

                // Estilo para celdas de totales
                var totalLabelStyle = new Cell()
                    .SetBackgroundColor(new DeviceRgb(240, 240, 240))
                    .SetBorder(new SolidBorder(ColorConstants.GRAY, 0.5f))
                    .SetPadding(8);

                var totalValueStyle = new Cell()
                    .SetBackgroundColor(ColorConstants.WHITE)
                    .SetBorder(new SolidBorder(ColorConstants.GRAY, 0.5f))
                    .SetPadding(8);

                // Agregar filas de totales
                totalesTable.AddCell(totalLabelStyle.Clone(true)
                    .Add(new Paragraph("Total Gravado:")
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.LEFT)));
                totalesTable.AddCell(totalValueStyle.Clone(true)
                    .Add(new Paragraph($"${totalGravado:N2}")
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.RIGHT)));

                totalesTable.AddCell(totalLabelStyle.Clone(true)
                    .Add(new Paragraph("Total Exento:")
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.LEFT)));
                totalesTable.AddCell(totalValueStyle.Clone(true)
                    .Add(new Paragraph($"${totalExento:N2}")
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.RIGHT)));

                totalesTable.AddCell(totalLabelStyle.Clone(true)
                    .Add(new Paragraph("Total IVA:")
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.LEFT)));
                totalesTable.AddCell(totalValueStyle.Clone(true)
                    .Add(new Paragraph($"${totalIva:N2}")
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.RIGHT)));

                // Fila de total general con estilo destacado
                totalesTable.AddCell(totalLabelStyle.Clone(true)
                    .SetBackgroundColor(new DeviceRgb(70, 70, 70))
                    .Add(new Paragraph("TOTAL GENERAL:")
                        .SetFontSize(11)
                        .SetFontColor(ColorConstants.WHITE)
                        .SetTextAlignment(TextAlignment.LEFT)));
                totalesTable.AddCell(totalValueStyle.Clone(true)
                    .SetBackgroundColor(new DeviceRgb(70, 70, 70))
                    .Add(new Paragraph($"${totalGeneral:N2}")
                        .SetFontSize(11)
                        .SetFontColor(ColorConstants.WHITE)
                        .SetTextAlignment(TextAlignment.RIGHT)));

                document.Add(totalesTable);

                // Pie de página profesional
                document.Add(new Paragraph("").SetMarginTop(30));

                var pieLinea = new Paragraph("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━")
                    .SetFontSize(8)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetFontColor(ColorConstants.GRAY)
                    .SetMarginBottom(5);
                document.Add(pieLinea);

                document.Add(new Paragraph($"Reporte generado el: {DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")}")
                    .SetFontSize(9)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetFontColor(ColorConstants.GRAY));

                document.Add(new Paragraph($"Total de registros: {facturas.Count()}")
                    .SetFontSize(9)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetFontColor(ColorConstants.GRAY));

                document.Close();

                var fileName = $"ReporteFacturas_{DateTime.Now:yyyyMMdd_HHmmss}.pdf";
                Response.Headers["Content-Disposition"] = $"attachment; filename={fileName}";
                TempData["Success"] = "Reporte PDF generado exitosamente";
                return File(memoryStream.ToArray(), "application/pdf");
            }
            catch (Exception ex)
            {
                TempData["Error"] = $"Error al generar reporte PDF: {ex.Message}";
                return RedirectToPage();
            }
        }

        // Método para generar reporte Excel de todas las facturas
        public async Task<IActionResult> OnGetGenerarReporteExcelAsync()
        {
            ExcelPackage.License.SetNonCommercialOrganization("My Noncommercial organization"); //This will also set the Company property to the organization name provided in the argument.
            try
            {
                var facturas = await ObtenerFacturasFiltradasAsync();
                
                if (!facturas.Any())
                {
                    TempData["Error"] = "No hay datos para generar el reporte Excel";
                    return RedirectToPage();
                }

                using var package = new ExcelPackage();


                // If you use EPPlus in a noncommercial context
                // according to the Polyform Noncommercial license:
                


                var worksheet = package.Workbook.Worksheets.Add("Reporte de Facturas");

                // Configurar encabezados
                var headers = new[] { 
                    "ID", "Estado", "Fecha", "Tipo DTE", "Código Generación", 
                    "Número Control", "Sello Recepción", "Sello Anulación",
                    "Total Gravado", "Total Exento", "IVA", "Total a Pagar"
                };

                // Agregar encabezados
                for (int i = 0; i < headers.Length; i++)
                {
                    worksheet.Cells[1, i + 1].Value = headers[i];
                    worksheet.Cells[1, i + 1].Style.Font.Bold = true;
                    worksheet.Cells[1, i + 1].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                    worksheet.Cells[1, i + 1].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                    worksheet.Cells[1, i + 1].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                }

                // Agregar datos (ordenados por fecha ascendente)
                var facturasOrdenadas = facturas
                    .OrderBy(f => f.Fecha)
                    .ThenBy(f => f.FacturaId)
                    .ToList();
                for (int row = 0; row < facturasOrdenadas.Count; row++)
                {
                    var factura = facturasOrdenadas[row];
                    var excelRow = row + 2;

                    worksheet.Cells[excelRow, 1].Value = factura.FacturaId;
                    worksheet.Cells[excelRow, 2].Value = factura.Anulada ? "Anulada" : "Activa";
                    worksheet.Cells[excelRow, 3].Value = factura.Fecha.ToString("dd/MM/yyyy HH:mm");
                    worksheet.Cells[excelRow, 4].Value = ObtenerTipoDTETexto(factura.TipoDTE);
                    worksheet.Cells[excelRow, 5].Value = factura.CodigoGeneracion;
                    worksheet.Cells[excelRow, 6].Value = factura.NumeroControl;
                    worksheet.Cells[excelRow, 7].Value = string.IsNullOrEmpty(factura.SelloRecepcion) ? "Pendiente" : factura.SelloRecepcion;
                    worksheet.Cells[excelRow, 8].Value = string.IsNullOrEmpty(factura.SelloAnulacion) ? "" : "Anulado";
                    worksheet.Cells[excelRow, 9].Value = factura.TotalGravado;
                    worksheet.Cells[excelRow, 10].Value = factura.TotalExento;
                    worksheet.Cells[excelRow, 11].Value = factura.TotalIva;
                    worksheet.Cells[excelRow, 12].Value = factura.TotalPagar;

                    // Aplicar formato de moneda a las columnas de montos
                    worksheet.Cells[excelRow, 9].Style.Numberformat.Format = "#,##0.00";
                    worksheet.Cells[excelRow, 10].Style.Numberformat.Format = "#,##0.00";
                    worksheet.Cells[excelRow, 11].Style.Numberformat.Format = "#,##0.00";
                    worksheet.Cells[excelRow, 12].Style.Numberformat.Format = "#,##0.00";
                    worksheet.Cells[excelRow, 12].Style.Font.Bold = true;

                    // Aplicar bordes
                    for (int col = 1; col <= 12; col++)
                    {
                        worksheet.Cells[excelRow, col].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                    }
                }

                // Agregar totales
                var lastRow = facturas.Count + 2;
                var documentosVenta = facturas.Where(f => DteReporteReglas.SignoVenta(f) != 0);
                var totalGravado = documentosVenta.Sum(f => DteReporteReglas.SignoVenta(f) * f.TotalGravado);
                var totalExento = documentosVenta.Sum(f => DteReporteReglas.SignoVenta(f) * f.TotalExento);
                var totalIva = documentosVenta.Sum(f => DteReporteReglas.SignoVenta(f) * f.TotalIva);
                var totalGeneral = documentosVenta.Sum(f => DteReporteReglas.SignoVenta(f) * f.TotalPagar);

                worksheet.Cells[lastRow + 1, 8].Value = "Total Gravado:";
                worksheet.Cells[lastRow + 1, 8].Style.Font.Bold = true;
                worksheet.Cells[lastRow + 1, 9].Value = totalGravado;
                worksheet.Cells[lastRow + 1, 9].Style.Numberformat.Format = "#,##0.00";

                worksheet.Cells[lastRow + 2, 8].Value = "Total Exento:";
                worksheet.Cells[lastRow + 2, 8].Style.Font.Bold = true;
                worksheet.Cells[lastRow + 2, 9].Value = totalExento;
                worksheet.Cells[lastRow + 2, 9].Style.Numberformat.Format = "#,##0.00";

                worksheet.Cells[lastRow + 3, 8].Value = "Total IVA:";
                worksheet.Cells[lastRow + 3, 8].Style.Font.Bold = true;
                worksheet.Cells[lastRow + 3, 9].Value = totalIva;
                worksheet.Cells[lastRow + 3, 9].Style.Numberformat.Format = "#,##0.00";

                worksheet.Cells[lastRow + 4, 8].Value = "VENTAS NETAS ACEPTADAS:";
                worksheet.Cells[lastRow + 4, 8].Style.Font.Bold = true;
                worksheet.Cells[lastRow + 4, 9].Value = totalGeneral;
                worksheet.Cells[lastRow + 4, 9].Style.Font.Bold = true;
                worksheet.Cells[lastRow + 4, 9].Style.Numberformat.Format = "#,##0.00";

                // Autoajustar columnas
                worksheet.Cells.AutoFitColumns();

                // Agregar información del filtro
                worksheet.Cells[lastRow + 6, 1].Value = $"Ambiente: {AmbienteFiltro} | Período: {FechaInicio?.ToString("dd/MM/yyyy")} - {FechaFin?.ToString("dd/MM/yyyy")}";
                worksheet.Cells[lastRow + 7, 1].Value = $"Reporte generado el: {DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")}";

                // =============================
                // Hoja: ANEXO CONSUMIDOR FINAL
                // (Consolidado por día)
                // =============================
                var wsAnexoCF = package.Workbook.Worksheets.Add("ANEXO CONSUMIDOR FINAL");
                var headersAnexoCF = new[] {
                    "Fecha", "Cantidad", "Primer Código", "Último Código",
                    "Gravado", "Exento", "IVA", "Total"
                };
                for (int i = 0; i < headersAnexoCF.Length; i++)
                {
                    wsAnexoCF.Cells[1, i + 1].Value = headersAnexoCF[i];
                    wsAnexoCF.Cells[1, i + 1].Style.Font.Bold = true;
                    wsAnexoCF.Cells[1, i + 1].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                    wsAnexoCF.Cells[1, i + 1].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                    wsAnexoCF.Cells[1, i + 1].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                }
                var cfValidas = facturas
                    .Where(f => DteReporteReglas.Tipo(f) == "01" && DteEstadoFiscal.EsAceptado(f))
                    .ToList();
                var consolidadoCF = cfValidas
                    .GroupBy(f => f.Fecha.Date)
                    .OrderBy(g => g.Key)
                    .Select(g => new
                    {
                        Fecha = g.Key,
                        Cantidad = g.Count(),
                        PrimerCodigo = g.OrderBy(x => x.Fecha).First().CodigoGeneracion,
                        UltimoCodigo = g.OrderByDescending(x => x.Fecha).First().CodigoGeneracion,
                        Gravado = g.Sum(x => x.TotalGravado),
                        Exento = g.Sum(x => x.TotalExento),
                        Iva = g.Sum(x => x.TotalIva),
                        Total = g.Sum(x => x.TotalPagar)
                    })
                    .ToList();
                var rowCF = 2;
                foreach (var item in consolidadoCF)
                {
                    wsAnexoCF.Cells[rowCF, 1].Value = item.Fecha.ToString("dd/MM/yyyy");
                    wsAnexoCF.Cells[rowCF, 2].Value = item.Cantidad;
                    wsAnexoCF.Cells[rowCF, 3].Value = item.PrimerCodigo ?? "";
                    wsAnexoCF.Cells[rowCF, 4].Value = item.UltimoCodigo ?? "";
                    wsAnexoCF.Cells[rowCF, 5].Value = item.Gravado;
                    wsAnexoCF.Cells[rowCF, 6].Value = item.Exento;
                    wsAnexoCF.Cells[rowCF, 7].Value = item.Iva;
                    wsAnexoCF.Cells[rowCF, 8].Value = item.Total;

                    wsAnexoCF.Cells[rowCF, 5].Style.Numberformat.Format = "#,##0.00";
                    wsAnexoCF.Cells[rowCF, 6].Style.Numberformat.Format = "#,##0.00";
                    wsAnexoCF.Cells[rowCF, 7].Style.Numberformat.Format = "#,##0.00";
                    wsAnexoCF.Cells[rowCF, 8].Style.Numberformat.Format = "#,##0.00";

                    for (int c = 1; c <= 8; c++)
                    {
                        wsAnexoCF.Cells[rowCF, c].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                    }
                    rowCF++;
                }
                // Totales consolidado CF
                wsAnexoCF.Cells[rowCF, 1].Value = "";
                rowCF++;
                var totalCantCF = consolidadoCF.Sum(x => x.Cantidad);
                var totalGravadoCF = consolidadoCF.Sum(x => x.Gravado);
                var totalExentoCF = consolidadoCF.Sum(x => x.Exento);
                var totalIvaCF = consolidadoCF.Sum(x => x.Iva);
                var totalGeneralCF = consolidadoCF.Sum(x => x.Total);

                wsAnexoCF.Cells[rowCF, 1].Value = "TOTALES:";
                wsAnexoCF.Cells[rowCF, 2].Value = totalCantCF;
                wsAnexoCF.Cells[rowCF, 5].Value = totalGravadoCF;
                wsAnexoCF.Cells[rowCF, 6].Value = totalExentoCF;
                wsAnexoCF.Cells[rowCF, 7].Value = totalIvaCF;
                wsAnexoCF.Cells[rowCF, 8].Value = totalGeneralCF;

                wsAnexoCF.Cells[rowCF, 5].Style.Numberformat.Format = "#,##0.00";
                wsAnexoCF.Cells[rowCF, 6].Style.Numberformat.Format = "#,##0.00";
                wsAnexoCF.Cells[rowCF, 7].Style.Numberformat.Format = "#,##0.00";
                wsAnexoCF.Cells[rowCF, 8].Style.Numberformat.Format = "#,##0.00";

                var totalRangeCF = wsAnexoCF.Cells[rowCF, 1, rowCF, 8];
                totalRangeCF.Style.Font.Bold = true;
                totalRangeCF.Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                totalRangeCF.Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                totalRangeCF.Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                wsAnexoCF.Cells.AutoFitColumns();

                // =============================
                // Hoja: ANEXO CONTRIBUYENTES
                // (Detalle individual CCF válidas)
                // =============================
                var wsAnexoCCF = package.Workbook.Worksheets.Add("ANEXO CONTRIBUYENTES");
                var headersAnexoCCF = new[] {
                    "Fecha", "Tipo", "Número Control", "Código Generación", "Sello Recepción",
                    "Gravado", "Exento", "IVA", "Total", "Estado"
                };
                for (int i = 0; i < headersAnexoCCF.Length; i++)
                {
                    wsAnexoCCF.Cells[1, i + 1].Value = headersAnexoCCF[i];
                    wsAnexoCCF.Cells[1, i + 1].Style.Font.Bold = true;
                    wsAnexoCCF.Cells[1, i + 1].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                    wsAnexoCCF.Cells[1, i + 1].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                    wsAnexoCCF.Cells[1, i + 1].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                }
                var ccfValidas = facturas
                    .Where(f => DteReporteReglas.Tipo(f) == "03" && DteEstadoFiscal.EsAceptado(f))
                    .OrderBy(f => f.Fecha)
                    .ToList();
                var rowCCF = 2;
                foreach (var f in ccfValidas)
                {
                    wsAnexoCCF.Cells[rowCCF, 1].Value = f.Fecha.ToString("dd/MM/yyyy");
                    wsAnexoCCF.Cells[rowCCF, 2].Value = "CCF";
                    wsAnexoCCF.Cells[rowCCF, 3].Value = f.NumeroControl ?? "";
                    wsAnexoCCF.Cells[rowCCF, 4].Value = f.CodigoGeneracion ?? "";
                    wsAnexoCCF.Cells[rowCCF, 5].Value = f.SelloRecepcion ?? "";
                    wsAnexoCCF.Cells[rowCCF, 6].Value = f.TotalGravado;
                    wsAnexoCCF.Cells[rowCCF, 7].Value = f.TotalExento;
                    wsAnexoCCF.Cells[rowCCF, 8].Value = f.TotalIva;
                    wsAnexoCCF.Cells[rowCCF, 9].Value = f.TotalPagar;
                    wsAnexoCCF.Cells[rowCCF, 10].Value = "Válida";

                    wsAnexoCCF.Cells[rowCCF, 6].Style.Numberformat.Format = "#,##0.00";
                    wsAnexoCCF.Cells[rowCCF, 7].Style.Numberformat.Format = "#,##0.00";
                    wsAnexoCCF.Cells[rowCCF, 8].Style.Numberformat.Format = "#,##0.00";
                    wsAnexoCCF.Cells[rowCCF, 9].Style.Numberformat.Format = "#,##0.00";

                    for (int c = 1; c <= 10; c++)
                    {
                        wsAnexoCCF.Cells[rowCCF, c].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                    }
                    rowCCF++;
                }
                // Totales CCF válidas
                wsAnexoCCF.Cells[rowCCF, 1].Value = "";
                rowCCF++;
                var totalGravadoCCF = ccfValidas.Sum(x => x.TotalGravado);
                var totalExentoCCF = ccfValidas.Sum(x => x.TotalExento);
                var totalIvaCCF = ccfValidas.Sum(x => x.TotalIva);
                var totalGeneralCCF = ccfValidas.Sum(x => x.TotalPagar);
                var totalRegsCCF = ccfValidas.Count;

                wsAnexoCCF.Cells[rowCCF, 1].Value = "TOTALES:";
                wsAnexoCCF.Cells[rowCCF, 6].Value = totalGravadoCCF;
                wsAnexoCCF.Cells[rowCCF, 7].Value = totalExentoCCF;
                wsAnexoCCF.Cells[rowCCF, 8].Value = totalIvaCCF;
                wsAnexoCCF.Cells[rowCCF, 9].Value = totalGeneralCCF;
                wsAnexoCCF.Cells[rowCCF, 10].Value = $"Registros: {totalRegsCCF}";

                wsAnexoCCF.Cells[rowCCF, 6].Style.Numberformat.Format = "#,##0.00";
                wsAnexoCCF.Cells[rowCCF, 7].Style.Numberformat.Format = "#,##0.00";
                wsAnexoCCF.Cells[rowCCF, 8].Style.Numberformat.Format = "#,##0.00";
                wsAnexoCCF.Cells[rowCCF, 9].Style.Numberformat.Format = "#,##0.00";

                var totalRangeCCF = wsAnexoCCF.Cells[rowCCF, 1, rowCCF, 10];
                totalRangeCCF.Style.Font.Bold = true;
                totalRangeCCF.Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                totalRangeCCF.Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                totalRangeCCF.Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                wsAnexoCCF.Cells.AutoFitColumns();

                // =====================================
                // Hoja: EXCLUIDAS CONSUMIDOR FINAL (CF)
                // =====================================
                var wsExcluidasCF = package.Workbook.Worksheets.Add("EXCLUIDAS CONSUMIDOR FINAL");
                var headersExcluidas = new[] {
                    "Fecha", "Tipo", "Número Control", "Código Generación", "Sello Recepción",
                    "Gravado", "Exento", "IVA", "Total", "Estado", "Motivo Exclusión", "Verificar Estado"
                };
                for (int i = 0; i < headersExcluidas.Length; i++)
                {
                    wsExcluidasCF.Cells[1, i + 1].Value = headersExcluidas[i];
                    wsExcluidasCF.Cells[1, i + 1].Style.Font.Bold = true;
                    wsExcluidasCF.Cells[1, i + 1].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                    wsExcluidasCF.Cells[1, i + 1].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                    wsExcluidasCF.Cells[1, i + 1].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                }
                var cfExcluidas = facturas
                    .Where(f => f.TipoDTE == 1 && (f.Anulada || string.IsNullOrEmpty(f.SelloRecepcion)))
                    .OrderBy(f => f.Fecha)
                    .ToList();
                var rowExCF = 2;
                foreach (var f in cfExcluidas)
                {
                    var estado = f.Anulada ? "Anulada" : (string.IsNullOrEmpty(f.SelloRecepcion) ? "Pendiente" : "Válida");
                    var motivo = f.Anulada ? "ANULADA" : (string.IsNullOrEmpty(f.SelloRecepcion) ? "SIN SELLO RECEPCION" : "");

                    wsExcluidasCF.Cells[rowExCF, 1].Value = f.Fecha.ToString("dd/MM/yyyy");
                    wsExcluidasCF.Cells[rowExCF, 2].Value = "CF";
                    wsExcluidasCF.Cells[rowExCF, 3].Value = f.NumeroControl ?? "";
                    wsExcluidasCF.Cells[rowExCF, 4].Value = f.CodigoGeneracion ?? "";
                    wsExcluidasCF.Cells[rowExCF, 5].Value = f.SelloRecepcion ?? "";
                    wsExcluidasCF.Cells[rowExCF, 6].Value = f.TotalGravado;
                    wsExcluidasCF.Cells[rowExCF, 7].Value = f.TotalExento;
                    wsExcluidasCF.Cells[rowExCF, 8].Value = f.TotalIva;
                    wsExcluidasCF.Cells[rowExCF, 9].Value = f.TotalPagar;
                    wsExcluidasCF.Cells[rowExCF, 10].Value = estado;
                    wsExcluidasCF.Cells[rowExCF, 11].Value = motivo;

                    // Hipervínculo para verificación pública si hay código de generación
                    if (!string.IsNullOrEmpty(f.CodigoGeneracion))
                    {
                        var url = DteReporteReglas.UrlConsulta(f);
                        wsExcluidasCF.Cells[rowExCF, 12].Value = "VERIFICAR";
                        wsExcluidasCF.Cells[rowExCF, 12].Hyperlink = new Uri(url);
                    }
                    else
                    {
                        wsExcluidasCF.Cells[rowExCF, 12].Value = "N/A";
                    }

                    wsExcluidasCF.Cells[rowExCF, 6].Style.Numberformat.Format = "#,##0.00";
                    wsExcluidasCF.Cells[rowExCF, 7].Style.Numberformat.Format = "#,##0.00";
                    wsExcluidasCF.Cells[rowExCF, 8].Style.Numberformat.Format = "#,##0.00";
                    wsExcluidasCF.Cells[rowExCF, 9].Style.Numberformat.Format = "#,##0.00";

                    for (int c = 1; c <= 12; c++)
                    {
                        wsExcluidasCF.Cells[rowExCF, c].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                    }

                    rowExCF++;
                }
                // Totales Excluidas CF
                wsExcluidasCF.Cells[rowExCF, 1].Value = "";
                rowExCF++;
                var totalSinSelloCF = cfExcluidas.Where(v => !v.Anulada && string.IsNullOrEmpty(v.SelloRecepcion)).Count();
                var montoSinSelloCF = cfExcluidas.Where(v => !v.Anulada && string.IsNullOrEmpty(v.SelloRecepcion)).Sum(v => v.TotalPagar);
                var totalAnuladasCF = cfExcluidas.Where(v => v.Anulada).Count();
                var montoAnuladasCF = cfExcluidas.Where(v => v.Anulada).Sum(v => v.TotalPagar);
                var totalGeneralExCF = cfExcluidas.Sum(v => v.TotalPagar);

                wsExcluidasCF.Cells[rowExCF, 1].Value = "TOTALES:";
                wsExcluidasCF.Cells[rowExCF, 9].Value = totalGeneralExCF;
                wsExcluidasCF.Cells[rowExCF, 9].Style.Numberformat.Format = "#,##0.00";
                wsExcluidasCF.Cells[rowExCF, 11].Value = $"Sin Sello: {totalSinSelloCF} (${montoSinSelloCF:N2}) | Anuladas: {totalAnuladasCF} (${montoAnuladasCF:N2})";

                var totalRangeExCF = wsExcluidasCF.Cells[rowExCF, 1, rowExCF, 12];
                totalRangeExCF.Style.Font.Bold = true;
                totalRangeExCF.Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                totalRangeExCF.Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                totalRangeExCF.Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                wsExcluidasCF.Cells.AutoFitColumns();

                // ==========================================
                // Hoja: EXCLUIDAS CONTRIBUYENTES (CCF)
                // ==========================================
                var wsExcluidasCCF = package.Workbook.Worksheets.Add("EXCLUIDAS CONTRIBUYENTES");
                for (int i = 0; i < headersExcluidas.Length; i++)
                {
                    wsExcluidasCCF.Cells[1, i + 1].Value = headersExcluidas[i];
                    wsExcluidasCCF.Cells[1, i + 1].Style.Font.Bold = true;
                    wsExcluidasCCF.Cells[1, i + 1].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                    wsExcluidasCCF.Cells[1, i + 1].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                    wsExcluidasCCF.Cells[1, i + 1].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                }
                var ccfExcluidas = facturas
                    .Where(f => (f.TipoDTE == 2 || f.TipoDTE == 3) && (f.Anulada || string.IsNullOrEmpty(f.SelloRecepcion)))
                    .OrderBy(f => f.Fecha)
                    .ToList();
                var rowExCCF = 2;
                foreach (var f in ccfExcluidas)
                {
                    var estado = f.Anulada ? "Anulada" : (string.IsNullOrEmpty(f.SelloRecepcion) ? "Pendiente" : "Válida");
                    var motivo = f.Anulada ? "ANULADA" : (string.IsNullOrEmpty(f.SelloRecepcion) ? "SIN SELLO RECEPCION" : "");

                    wsExcluidasCCF.Cells[rowExCCF, 1].Value = f.Fecha.ToString("dd/MM/yyyy");
                    wsExcluidasCCF.Cells[rowExCCF, 2].Value = "CCF";
                    wsExcluidasCCF.Cells[rowExCCF, 3].Value = f.NumeroControl ?? "";
                    wsExcluidasCCF.Cells[rowExCCF, 4].Value = f.CodigoGeneracion ?? "";
                    wsExcluidasCCF.Cells[rowExCCF, 5].Value = f.SelloRecepcion ?? "";
                    wsExcluidasCCF.Cells[rowExCCF, 6].Value = f.TotalGravado;
                    wsExcluidasCCF.Cells[rowExCCF, 7].Value = f.TotalExento;
                    wsExcluidasCCF.Cells[rowExCCF, 8].Value = f.TotalIva;
                    wsExcluidasCCF.Cells[rowExCCF, 9].Value = f.TotalPagar;
                    wsExcluidasCCF.Cells[rowExCCF, 10].Value = estado;
                    wsExcluidasCCF.Cells[rowExCCF, 11].Value = motivo;

                    if (!string.IsNullOrEmpty(f.CodigoGeneracion))
                    {
                        var url = DteReporteReglas.UrlConsulta(f);
                        wsExcluidasCCF.Cells[rowExCCF, 12].Value = "VERIFICAR";
                        wsExcluidasCCF.Cells[rowExCCF, 12].Hyperlink = new Uri(url);
                    }
                    else
                    {
                        wsExcluidasCCF.Cells[rowExCCF, 12].Value = "N/A";
                    }

                    wsExcluidasCCF.Cells[rowExCCF, 6].Style.Numberformat.Format = "#,##0.00";
                    wsExcluidasCCF.Cells[rowExCCF, 7].Style.Numberformat.Format = "#,##0.00";
                    wsExcluidasCCF.Cells[rowExCCF, 8].Style.Numberformat.Format = "#,##0.00";
                    wsExcluidasCCF.Cells[rowExCCF, 9].Style.Numberformat.Format = "#,##0.00";

                    for (int c = 1; c <= 12; c++)
                    {
                        wsExcluidasCCF.Cells[rowExCCF, c].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                    }

                    rowExCCF++;
                }
                // Totales Excluidas CCF
                wsExcluidasCCF.Cells[rowExCCF, 1].Value = "";
                rowExCCF++;
                var totalSinSelloCCF = ccfExcluidas.Where(v => !v.Anulada && string.IsNullOrEmpty(v.SelloRecepcion)).Count();
                var montoSinSelloCCF = ccfExcluidas.Where(v => !v.Anulada && string.IsNullOrEmpty(v.SelloRecepcion)).Sum(v => v.TotalPagar);
                var totalAnuladasCCF2 = ccfExcluidas.Where(v => v.Anulada).Count();
                var montoAnuladasCCF2 = ccfExcluidas.Where(v => v.Anulada).Sum(v => v.TotalPagar);
                var totalGeneralExCCF = ccfExcluidas.Sum(v => v.TotalPagar);

                wsExcluidasCCF.Cells[rowExCCF, 1].Value = "TOTALES:";
                wsExcluidasCCF.Cells[rowExCCF, 9].Value = totalGeneralExCCF;
                wsExcluidasCCF.Cells[rowExCCF, 9].Style.Numberformat.Format = "#,##0.00";
                wsExcluidasCCF.Cells[rowExCCF, 11].Value = $"Sin Sello: {totalSinSelloCCF} (${montoSinSelloCCF:N2}) | Anuladas: {totalAnuladasCCF2} (${montoAnuladasCCF2:N2})";

                var totalRangeExCCF = wsExcluidasCCF.Cells[rowExCCF, 1, rowExCCF, 12];
                totalRangeExCCF.Style.Font.Bold = true;
                totalRangeExCCF.Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                totalRangeExCCF.Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                totalRangeExCCF.Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                wsExcluidasCCF.Cells.AutoFitColumns();

                // =============================
                // Hoja: ANEXO DONACIONES
                // (Detalle individual DON válidas)
                // =============================
                var wsAnexoDON = package.Workbook.Worksheets.Add("ANEXO DONACIONES");
                var headersAnexoDON = new[] {
                    "Fecha", "Tipo", "Número Control", "Código Generación", "Sello Recepción",
                    "Gravado", "Exento", "IVA", "Total", "Estado"
                };
                for (int i = 0; i < headersAnexoDON.Length; i++)
                {
                    wsAnexoDON.Cells[1, i + 1].Value = headersAnexoDON[i];
                    wsAnexoDON.Cells[1, i + 1].Style.Font.Bold = true;
                    wsAnexoDON.Cells[1, i + 1].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                    wsAnexoDON.Cells[1, i + 1].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                    wsAnexoDON.Cells[1, i + 1].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                }
                var donValidas = facturas
                    .Where(f => DteReporteReglas.Tipo(f) == "15" && DteEstadoFiscal.EsAceptado(f))
                    .OrderBy(f => f.Fecha)
                    .ToList();
                var rowDON = 2;
                foreach (var f in donValidas)
                {
                    wsAnexoDON.Cells[rowDON, 1].Value = f.Fecha.ToString("dd/MM/yyyy");
                    wsAnexoDON.Cells[rowDON, 2].Value = "DON";
                    wsAnexoDON.Cells[rowDON, 3].Value = f.NumeroControl ?? "";
                    wsAnexoDON.Cells[rowDON, 4].Value = f.CodigoGeneracion ?? "";
                    wsAnexoDON.Cells[rowDON, 5].Value = f.SelloRecepcion ?? "";
                    wsAnexoDON.Cells[rowDON, 6].Value = f.TotalGravado;
                    wsAnexoDON.Cells[rowDON, 7].Value = f.TotalExento;
                    wsAnexoDON.Cells[rowDON, 8].Value = f.TotalIva;
                    wsAnexoDON.Cells[rowDON, 9].Value = f.TotalPagar;
                    wsAnexoDON.Cells[rowDON, 10].Value = "Válida";

                    wsAnexoDON.Cells[rowDON, 6].Style.Numberformat.Format = "#,##0.00";
                    wsAnexoDON.Cells[rowDON, 7].Style.Numberformat.Format = "#,##0.00";
                    wsAnexoDON.Cells[rowDON, 8].Style.Numberformat.Format = "#,##0.00";
                    wsAnexoDON.Cells[rowDON, 9].Style.Numberformat.Format = "#,##0.00";

                    for (int c = 1; c <= 10; c++)
                    {
                        wsAnexoDON.Cells[rowDON, c].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                    }
                    rowDON++;
                }
                // Totales DON válidas
                wsAnexoDON.Cells[rowDON, 1].Value = "";
                rowDON++;
                var totalGravadoDON = donValidas.Sum(x => x.TotalGravado);
                var totalExentoDON = donValidas.Sum(x => x.TotalExento);
                var totalIvaDON = donValidas.Sum(x => x.TotalIva);
                var totalGeneralDON = donValidas.Sum(x => x.TotalPagar);
                var totalRegsDON = donValidas.Count;

                wsAnexoDON.Cells[rowDON, 1].Value = "TOTALES:";
                wsAnexoDON.Cells[rowDON, 6].Value = totalGravadoDON;
                wsAnexoDON.Cells[rowDON, 7].Value = totalExentoDON;
                wsAnexoDON.Cells[rowDON, 8].Value = totalIvaDON;
                wsAnexoDON.Cells[rowDON, 9].Value = totalGeneralDON;
                wsAnexoDON.Cells[rowDON, 10].Value = $"Registros: {totalRegsDON}";

                wsAnexoDON.Cells[rowDON, 6].Style.Numberformat.Format = "#,##0.00";
                wsAnexoDON.Cells[rowDON, 7].Style.Numberformat.Format = "#,##0.00";
                wsAnexoDON.Cells[rowDON, 8].Style.Numberformat.Format = "#,##0.00";
                wsAnexoDON.Cells[rowDON, 9].Style.Numberformat.Format = "#,##0.00";

                var totalRangeDON = wsAnexoDON.Cells[rowDON, 1, rowDON, 10];
                totalRangeDON.Style.Font.Bold = true;
                totalRangeDON.Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                totalRangeDON.Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                totalRangeDON.Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                wsAnexoDON.Cells.AutoFitColumns();

                // ==========================================
                // Hoja: EXCLUIDAS DONACIONES (DON)
                // ==========================================
                var wsExcluidasDON = package.Workbook.Worksheets.Add("EXCLUIDAS DONACIONES");
                for (int i = 0; i < headersExcluidas.Length; i++)
                {
                    wsExcluidasDON.Cells[1, i + 1].Value = headersExcluidas[i];
                    wsExcluidasDON.Cells[1, i + 1].Style.Font.Bold = true;
                    wsExcluidasDON.Cells[1, i + 1].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                    wsExcluidasDON.Cells[1, i + 1].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                    wsExcluidasDON.Cells[1, i + 1].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                }
                var donExcluidas = facturas
                    .Where(f => f.TipoDTE == 15 && (f.Anulada || string.IsNullOrEmpty(f.SelloRecepcion)))
                    .OrderBy(f => f.Fecha)
                    .ToList();
                var rowExDON = 2;
                foreach (var f in donExcluidas)
                {
                    var estado = f.Anulada ? "Anulada" : (string.IsNullOrEmpty(f.SelloRecepcion) ? "Pendiente" : "Válida");
                    var motivo = f.Anulada ? "ANULADA" : (string.IsNullOrEmpty(f.SelloRecepcion) ? "SIN SELLO RECEPCION" : "");

                    wsExcluidasDON.Cells[rowExDON, 1].Value = f.Fecha.ToString("dd/MM/yyyy");
                    wsExcluidasDON.Cells[rowExDON, 2].Value = "DON";
                    wsExcluidasDON.Cells[rowExDON, 3].Value = f.NumeroControl ?? "";
                    wsExcluidasDON.Cells[rowExDON, 4].Value = f.CodigoGeneracion ?? "";
                    wsExcluidasDON.Cells[rowExDON, 5].Value = f.SelloRecepcion ?? "";
                    wsExcluidasDON.Cells[rowExDON, 6].Value = f.TotalGravado;
                    wsExcluidasDON.Cells[rowExDON, 7].Value = f.TotalExento;
                    wsExcluidasDON.Cells[rowExDON, 8].Value = f.TotalIva;
                    wsExcluidasDON.Cells[rowExDON, 9].Value = f.TotalPagar;
                    wsExcluidasDON.Cells[rowExDON, 10].Value = estado;
                    wsExcluidasDON.Cells[rowExDON, 11].Value = motivo;

                    if (!string.IsNullOrEmpty(f.CodigoGeneracion))
                    {
                        var url = DteReporteReglas.UrlConsulta(f);
                        wsExcluidasDON.Cells[rowExDON, 12].Value = "VERIFICAR";
                        wsExcluidasDON.Cells[rowExDON, 12].Hyperlink = new Uri(url);
                    }
                    else
                    {
                        wsExcluidasDON.Cells[rowExDON, 12].Value = "N/A";
                    }

                    wsExcluidasDON.Cells[rowExDON, 6].Style.Numberformat.Format = "#,##0.00";
                    wsExcluidasDON.Cells[rowExDON, 7].Style.Numberformat.Format = "#,##0.00";
                    wsExcluidasDON.Cells[rowExDON, 8].Style.Numberformat.Format = "#,##0.00";
                    wsExcluidasDON.Cells[rowExDON, 9].Style.Numberformat.Format = "#,##0.00";

                    for (int c = 1; c <= 12; c++)
                    {
                        wsExcluidasDON.Cells[rowExDON, c].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                    }

                    rowExDON++;
                }
                // Totales Excluidas DON
                wsExcluidasDON.Cells[rowExDON, 1].Value = "";
                rowExDON++;
                var totalSinSelloDON = donExcluidas.Where(v => !v.Anulada && string.IsNullOrEmpty(v.SelloRecepcion)).Count();
                var montoSinSelloDON = donExcluidas.Where(v => !v.Anulada && string.IsNullOrEmpty(v.SelloRecepcion)).Sum(v => v.TotalPagar);
                var totalAnuladasDON = donExcluidas.Where(v => v.Anulada).Count();
                var montoAnuladasDON = donExcluidas.Where(v => v.Anulada).Sum(v => v.TotalPagar);
                var totalGeneralExDON = donExcluidas.Sum(v => v.TotalPagar);

                wsExcluidasDON.Cells[rowExDON, 1].Value = "TOTALES:";
                wsExcluidasDON.Cells[rowExDON, 9].Value = totalGeneralExDON;
                wsExcluidasDON.Cells[rowExDON, 9].Style.Numberformat.Format = "#,##0.00";
                wsExcluidasDON.Cells[rowExDON, 11].Value = $"Sin Sello: {totalSinSelloDON} (${montoSinSelloDON:N2}) | Anuladas: {totalAnuladasDON} (${montoAnuladasDON:N2})";

                var totalRangeExDON = wsExcluidasDON.Cells[rowExDON, 1, rowExDON, 12];
                totalRangeExDON.Style.Font.Bold = true;
                totalRangeExDON.Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                totalRangeExDON.Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
                totalRangeExDON.Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
                wsExcluidasDON.Cells.AutoFitColumns();

                var fileName = $"ReporteFacturas_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
                var content = package.GetAsByteArray();
                
                Response.Headers["Content-Disposition"] = $"attachment; filename={fileName}";
                TempData["Success"] = "Reporte Excel generado exitosamente";
                return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
            }
            catch (Exception ex)
            {
                TempData["Error"] = $"Error al generar reporte Excel: {ex.Message}";
                return RedirectToPage();
            }
        }

        public async Task<IActionResult> OnPostConciliarAsync(int id,
            [FromServices] IDteConciliacionService conciliacion, CancellationToken cancellationToken)
        {
            try { TempData["Success"] = await conciliacion.ConciliarAsync(id, cancellationToken); }
            catch (Exception) { TempData["Error"] = "No pudo completarse la consulta fiscal. Se conserva el documento sin retransmitirlo."; }
            return RedirectToPage(new { FechaInicio, FechaFin, EstadoFiltro, AmbienteFiltro, PaginaActual });
        }

        public async Task<IActionResult> OnPostEnviarCorreoAsync(int id, string correo)
        {
            try
            {
                // Siempre devolver JSON para peticiones AJAX
                var isAjax = Request.Headers["X-Requested-With"] == "XMLHttpRequest";
                var factura = await _context.Facturas.FindAsync(id);

                if (factura == null)
                {
                    if (isAjax)
                    {
                        return new JsonResult(new { success = false, message = "Factura no encontrada." });
                    }
                    TempData["Error"] = "Factura no encontrada.";
                    return RedirectToPage();
                }

                // Verificar que la factura tenga sello de recepción
                if (string.IsNullOrEmpty(factura.SelloRecepcion))
                {
                    if (isAjax)
                    {
                        return new JsonResult(new { success = false, message = "Esta factura no tiene sello de recepción y no puede ser enviada por correo." });
                    }
                    TempData["Error"] = "Esta factura no tiene sello de recepción y no puede ser enviada por correo.";
                    return RedirectToPage();
                }

                if (string.IsNullOrEmpty(factura.JsonDte))
                {
                    if (isAjax)
                    {
                        return new JsonResult(new { success = false, message = "No hay JSON asociado a esta factura." });
                    }
                    TempData["Error"] = "No hay JSON asociado a esta factura.";
                    return RedirectToPage();
                }

                var jsonObj = JObject.Parse(factura.JsonDte);
                var correoReceptor = ExtraerCorreoReceptor(factura, jsonObj);

                // Si no se proporciona correo, usar el del receptor
                if (string.IsNullOrEmpty(correo))
                {
                    correo = correoReceptor;
                }

                if (string.IsNullOrEmpty(correo))
                {
                    if (isAjax)
                    {
                        return new JsonResult(new { success = false, message = "No se ha proporcionado un correo electrónico válido." });
                    }
                    TempData["Error"] = "No se ha proporcionado un correo electrónico válido.";
                    return RedirectToPage();
                }

                var root = JObject.Parse(factura.JsonDte);
                var tipoDteEntrada = factura.TipoDteCodigo
                    ?? root["identificacion"]?.Value<string>("tipoDte")
                    ?? root["identificacion"]?.Value<string>("tipoEvento")
                    ?? factura.TipoDTE.ToString();
                var tipoDte = _jsonFactory.ObtenerTipoCanonico(tipoDteEntrada);

                await _emailQueue.ReencolarDteAsync(
                    factura,
                    tipoDte,
                    factura.JsonDte,
                    factura.SelloRecepcion,
                    correo);

                var message = $"El correo quedó en cola para enviarse a {correo}.";
                if (isAjax)
                    return new JsonResult(new { success = true, message });

                TempData["Success"] = message;
                return RedirectToPage();
            }
            catch (Exception ex)
            {
                var isAjax = Request.Headers["X-Requested-With"] == "XMLHttpRequest";
                if (isAjax)
                {
                    return new JsonResult(new { success = false, message = $"Error al enviar correo: {ex.Message}" });
                }
                TempData["Error"] = $"Error al enviar correo: {ex.Message}";
                return RedirectToPage();
            }
        }
    }
}

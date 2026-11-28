using Newtonsoft.Json.Linq;
using SRAUMOAR.Entidades.Colecturia;
using SRAUMOAR.Servicios.FacturacionElectronica;
using Xunit;

namespace SRAUMOAR.Tests;

public class CsvFiscalMensualTests
{
    private static readonly DateTime Periodo = new(2026, 11, 1);

    [Fact]
    public void ConsumidorAgrupaElDiaYConservaExentasEnUtf8SinBom()
    {
        var primero = Documento("01", """{"totalExenta":12.50,"montoTotalOperacion":12.50}""", "{}");
        var ultimo = Documento("01", """{"totalGravada":20,"montoTotalOperacion":20}""", "{}");
        var fila = Assert.Single(CsvFiscalMensual.AgruparConsumidor(
            [CsvFiscalMensual.Fila(primero, "ventas-consumidor", ["4", "2"], Periodo),
             CsvFiscalMensual.Fila(ultimo, "ventas-consumidor", ["4", "2"], Periodo)]));
        var c = fila.Split(';');
        Assert.Equal(23, c.Length);
        Assert.Equal(primero.CodigoGeneracion.Replace("-", ""), c[7]);
        Assert.Equal(ultimo.CodigoGeneracion.Replace("-", ""), c[8]);
        Assert.Equal("12.50", c[10]);
        Assert.Equal("20.00", c[13]);
        Assert.Equal("32.50", c[19]);
        Assert.Equal((byte)'3', CsvFiscalMensual.Codificar([fila])[0]);
    }

    [Fact]
    public void SujetoExcluidoUsaCompraBrutaYNoConfundeRetencionDeRentaConIva()
    {
        var dte = Documento("14", """{"totalCompra":100,"reteRenta":10,"totalPagar":90}""",
            """{"tipoDocumento":"13","numDocumento":"12345678-9","nombre":"Proveedor"}""");
        var c = CsvFiscalMensual.Fila(dte, "sujetos-excluidos", ["1", "2", "4", "2"], Periodo).Split(';');
        Assert.Equal(13, c.Length);
        Assert.Equal("2", c[0]);
        Assert.Equal("100.00", c[6]);
        Assert.Equal("0.00", c[7]);
    }

    [Fact]
    public void DonacionUsaDuiYSelloDeRecepcion()
    {
        var dte = Documento("15", """{"valorTotal":25}""",
            """{"tipoDocumento":"13","numDocumento":"12345678-9","nombre":"Donante","codDomiciliado":1}""");
        var c = CsvFiscalMensual.Fila(dte, "f960", ["0123"], Periodo).Split(';');
        Assert.Equal(10, c.Length);
        Assert.Equal("", c[1]);
        Assert.Equal("0123", c[3]);
        Assert.Equal(dte.SelloRecepcion, c[5]);
        Assert.Equal("123456789", c[8]);
        Assert.Equal("112026", c[9]);
    }

    private static Factura Documento(string tipo, string resumen, string receptor) => new()
    {
        TipoDteCodigo = tipo,
        CodigoGeneracion = Guid.NewGuid().ToString("D"),
        SelloRecepcion = new string('A', 40),
        NumeroControl = $"DTE-{tipo}-M001P001-000000000000001",
        JsonDte = new JObject
        {
            ["identificacion"] = new JObject { ["fecEmi"] = "2026-11-30" },
            ["resumen"] = JObject.Parse(resumen),
            ["receptor"] = JObject.Parse(receptor)
        }.ToString()
    };
}

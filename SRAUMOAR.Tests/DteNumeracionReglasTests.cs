using SRAUMOAR.Servicios;
using Xunit;

namespace SRAUMOAR.Tests;

public class DteNumeracionReglasTests
{
    [Fact]
    public void FormateaNumeroControlCon31CaracteresY15Digitos()
    {
        var numero = DteNumeracionReglas.FormatearNumeroControl("01", "M001", "P001", 1);

        Assert.Equal("DTE-01-M001P001-000000000000001", numero);
        Assert.Equal(31, numero.Length);
    }

    [Fact]
    public void PermiteCompartirLaSecuenciaEntreTiposYPuntosDeVenta()
    {
        var primero = DteNumeracionReglas.FormatearNumeroControl("01", "M001", "P001", 1);
        var segundoTipo = DteNumeracionReglas.FormatearNumeroControl("03", "M001", "P002", 2);
        var segundoEstablecimiento = DteNumeracionReglas.FormatearNumeroControl("05", "M002", "P001", 1);

        Assert.EndsWith("000000000000001", primero);
        Assert.EndsWith("000000000000002", segundoTipo);
        Assert.EndsWith("000000000000001", segundoEstablecimiento);
    }

    [Fact]
    public void LeeLasPartesDelNumeroControl()
    {
        var valido = DteNumeracionReglas.TryObtenerPartes(
            "DTE-06-S123P987-000000000000042", out var tipo, out var ubicacion, out var consecutivo);

        Assert.True(valido);
        Assert.Equal("06", tipo);
        Assert.Equal("S123P987", ubicacion);
        Assert.Equal(42, consecutivo);
    }

    [Theory]
    [InlineData("DTE-01-M001P001-00000000000001")]
    [InlineData("DTE-01-M001P001-000000000000000")]
    [InlineData("DTE-01-M001P001-000000000000001-EXTRA")]
    public void RechazaNumeroControlQueNoCumpleLaLongitudExacta(string numero)
    {
        Assert.False(DteNumeracionReglas.TryObtenerPartes(numero, out _, out _, out _));
    }

    [Fact]
    public void RechazaCodigosDeUbicacionInvalidosYOtrosExcesos()
    {
        Assert.Throws<ArgumentException>(() => DteNumeracionReglas.FormatearNumeroControl("1", "M001", "P001", 1));
        Assert.Throws<ArgumentException>(() => DteNumeracionReglas.FormatearNumeroControl("99", "M001", "P001", 1));
        Assert.Throws<ArgumentException>(() => DteNumeracionReglas.FormatearNumeroControl("01", "M01", "P001", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DteNumeracionReglas.FormatearNumeroControl("01", "M001", "P001", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DteNumeracionReglas.FormatearNumeroControl("01", "M001", "P001", DteNumeracionReglas.MaximoConsecutivo + 1));
    }

    [Theory]
    [InlineData(null, "ESTABLECIMIENTO")]
    [InlineData("establecimiento", "ESTABLECIMIENTO")]
    [InlineData("centralizada", "CENTRALIZADA")]
    [InlineData("legado", "LEGADO")]
    public void NormalizaModoConPredeterminadoNormativo(string? modo, string esperado)
    {
        Assert.Equal(esperado, DteNumeracionReglas.NormalizarModo(modo));
    }
}

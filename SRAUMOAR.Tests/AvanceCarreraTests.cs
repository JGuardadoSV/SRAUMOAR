using SRAUMOAR.Entidades.Historial;
using SRAUMOAR.Servicios;
using Xunit;

namespace SRAUMOAR.Tests;

public class AvanceCarreraTests
{
    [Fact]
    public void CambioDePensumUsaElUltimoPeriodoYLasEquivalenciasDeDestino()
    {
        var anterior = Ciclo("02-2024", 10, Enumerable.Range(101, 4).Select(Aprobada).ToArray());
        var actual = Ciclo("1/2025", 20, Enumerable.Range(1, 14).Select(Aprobada).ToArray());
        var equivalencias = Ciclo("EQUIV", null, Equivalencia(15), Equivalencia(16));
        anterior.FechaRegistro = actual.FechaRegistro.AddDays(1);

        var calculadora = new CalculadoraAvanceCarrera(
            [Historial(1, actual), Historial(1, anterior, equivalencias)], 1);
        var avance = calculadora.Calcular(Enumerable.Range(1, 40));

        Assert.Equal(20, calculadora.PensumId);
        Assert.NotNull(avance);
        Assert.Equal(16, avance.Aprobadas);
        Assert.Equal(40, avance.Total);
        Assert.Equal(40m, avance.Porcentaje);
        Assert.Equal(4, anterior.MateriasHistorial!.Count);
        Assert.Equal(2, equivalencias.MateriasHistorial!.Count);
    }

    [Fact]
    public void IntentosRepetidosYEquivalenciaCuentanUnaSolaVez()
    {
        var calculadora = new CalculadoraAvanceCarrera([Historial(1,
            Ciclo("01-2025", 20, new HistorialMateria { MateriaId = 1 }, Aprobada(1)),
            Ciclo("02-2025", 20, Aprobada(1), new HistorialMateria { MateriaId = 2 }),
            Ciclo("EQUIV", null, Equivalencia(1)))], 1);

        var avance = calculadora.Calcular([1, 2, 3]);

        Assert.NotNull(avance);
        Assert.Equal(1, avance.Aprobadas);
        Assert.Equal(33.3m, avance.Porcentaje);
    }

    [Fact]
    public void ExcluyeOtrosHistorialesYMateriasManualesSinVinculo()
    {
        var manual = new HistorialMateria
        {
            Aprobada = true, Equivalencia = true, MateriaCodigoLibre = "MAT101",
            MateriaNombreLibre = "Matemática", Promedio = 9m
        };
        var calculadora = new CalculadoraAvanceCarrera([
            Historial(1, Ciclo("01-2025", 20, Aprobada(1)), Ciclo("02-2025", null, manual)),
            Historial(2, Ciclo("01-2026", 30, Aprobada(2))),
            Historial(null, Ciclo("02-2026", 40, Aprobada(3)))
        ], 1);

        Assert.Equal(20, calculadora.PensumId);
        Assert.Equal(new AvanceCarrera(1, 3), calculadora.Calcular([1, 2, 3]));
        Assert.Null(manual.MateriaId);
        Assert.Equal(9m, manual.Promedio);
    }

    [Fact]
    public void DosPensumsEnElMismoPeriodoMasRecienteDejanElAvanceSinDeterminar()
    {
        var calculadora = new CalculadoraAvanceCarrera([Historial(1,
            Ciclo("02-2024", 10), Ciclo("01-2025", 20), Ciclo("1/2025", 30))], 1);

        Assert.Null(calculadora.PensumId);
        Assert.Null(calculadora.Calcular([1]));
    }

    [Fact]
    public void DosRegistrosDelMismoPensumEnElUltimoPeriodoSonCompatibles()
    {
        var calculadora = new CalculadoraAvanceCarrera([Historial(1,
            Ciclo("01-2025", 10), Ciclo("02-2025", 20, Aprobada(1)), Ciclo("2/2025", 20, Aprobada(2)))], 1);

        Assert.Equal(20, calculadora.PensumId);
        Assert.Equal(new AvanceCarrera(2, 3), calculadora.Calcular([1, 2, 3]));
    }

    [Fact]
    public void SinHistorialOSinPensumAcademicoNoHayAvance()
    {
        Assert.Null(new CalculadoraAvanceCarrera([], 1).PensumId);
        var calculadora = new CalculadoraAvanceCarrera([Historial(1,
            Ciclo("01-2025", null), Ciclo("EQUIV", 20, Equivalencia(1)), Ciclo("sin fecha", 30))], 1);

        Assert.Null(calculadora.PensumId);
        Assert.Null(calculadora.Calcular([1]));
    }

    [Fact]
    public void PensumSinMateriasNoEquivaleACeroPorCiento()
    {
        var calculadora = new CalculadoraAvanceCarrera([Historial(1, Ciclo("01-2025", 20))], 1);

        Assert.Null(calculadora.Calcular([]));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(40, 100)]
    public void PensumConMateriasPermiteCeroYCienPorCiento(int cantidad, int porcentaje)
    {
        var ciclo = Ciclo("01-2025", 20, Enumerable.Range(1, cantidad).Select(Aprobada).ToArray());
        var calculadora = new CalculadoraAvanceCarrera([Historial(1, ciclo)], 1);

        var avance = calculadora.Calcular(Enumerable.Range(1, 40));

        Assert.NotNull(avance);
        Assert.Equal(cantidad, avance.Aprobadas);
        Assert.Equal(40, avance.Total);
        Assert.Equal((decimal)porcentaje, avance.Porcentaje);
    }

    private static HistorialAcademico Historial(int? carrera, params HistorialCiclo[] ciclos) =>
        new() { CarreraId = carrera, CiclosHistorial = ciclos };

    private static HistorialCiclo Ciclo(string periodo, int? pensum, params HistorialMateria[] materias) =>
        new() { CicloTexto = periodo, PensumId = pensum, MateriasHistorial = materias };

    private static HistorialMateria Aprobada(int id) => new() { MateriaId = id, Aprobada = true };

    private static HistorialMateria Equivalencia(int id) =>
        new() { MateriaId = id, Aprobada = true, Equivalencia = true };
}

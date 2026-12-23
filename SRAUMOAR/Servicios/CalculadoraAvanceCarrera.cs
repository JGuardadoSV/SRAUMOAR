using SRAUMOAR.Entidades.Historial;

namespace SRAUMOAR.Servicios;

public sealed record AvanceCarrera(int Aprobadas, int Total)
{
    public decimal Porcentaje => Math.Round(100m * Aprobadas / Total, 1);
}

public sealed class CalculadoraAvanceCarrera
{
    private readonly HistorialCiclo[] _ciclos;
    public int? PensumId { get; }

    public CalculadoraAvanceCarrera(IEnumerable<HistorialAcademico> historiales, int carreraId)
    {
        _ciclos = historiales
            .Where(h => h.CarreraId == carreraId)
            .SelectMany(h => h.CiclosHistorial ?? [])
            .ToArray();

        // EQUIV aporta aprobaciones, pero no determina el último ciclo académico.
        var ultimoCiclo = _ciclos
            .Where(c => c.PensumId is > 0)
            .GroupBy(c => LeerPeriodo(c.CicloTexto))
            .Where(g => g.Key.HasValue)
            .OrderByDescending(g => g.Key)
            .FirstOrDefault();

        var pensums = ultimoCiclo?.Select(c => c.PensumId).Distinct().ToArray();
        PensumId = pensums is [var unico] ? unico : null;
    }

    public AvanceCarrera? Calcular(IEnumerable<int> materiasDelPensum)
    {
        var materias = materiasDelPensum.ToHashSet();
        if (PensumId is null || materias.Count == 0)
            return null;

        // Una equivalencia aprobada ya contiene el ID de la materia de destino.
        var aprobadas = _ciclos
            .SelectMany(c => c.MateriasHistorial ?? [])
            .Where(m => m.Aprobada && m.MateriaId is int id && materias.Contains(id))
            .Select(m => m.MateriaId)
            .Distinct()
            .Count();

        return new AvanceCarrera(aprobadas, materias.Count);
    }

    private static (int Anio, int Ciclo)? LeerPeriodo(string? texto)
    {
        var partes = texto?.Split(['-', '/']);
        if (partes is { Length: 2 } &&
            int.TryParse(partes[0], out var ciclo) && ciclo > 0 &&
            int.TryParse(partes[1], out var anio) && anio > 0)
        {
            return (anio, ciclo);
        }

        return null;
    }
}

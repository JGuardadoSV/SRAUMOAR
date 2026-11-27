using Microsoft.EntityFrameworkCore;
using SRAUMOAR.Entidades.Alumnos;

namespace SRAUMOAR.Servicios
{
    public interface IAlumnoService
    {
        Task<IList<Alumno>> ObtenerAlumnosAsync();
        Task<int> ObtenerTotalAlumnosAsync();
        Task<IList<Alumno>> ObtenerAlumnosPaginadosAsync(int pageNumber, int pageSize);
        Task<int> ObtenerTotalAlumnosAsync(string? busqueda);
        Task<IList<Alumno>> ObtenerAlumnosPaginadosAsync(string? busqueda, int pageNumber, int pageSize);
    }

    public class AlumnoService : IAlumnoService
    {
        private readonly SRAUMOAR.Modelos.Contexto _context;

        public AlumnoService(SRAUMOAR.Modelos.Contexto context)
        {
            _context = context;
        }

        public async Task<IList<Alumno>> ObtenerAlumnosAsync()
        {
            return await _context.Alumno.Include(x => x.Usuario).ToListAsync();
        }

        public async Task<int> ObtenerTotalAlumnosAsync()
        {
            return await _context.Alumno.CountAsync();
        }

        public async Task<IList<Alumno>> ObtenerAlumnosPaginadosAsync(int pageNumber, int pageSize)
        {
            return await _context.Alumno
                .Include(x => x.Usuario)
                .OrderByDescending(x => x.FechaDeRegistro)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();
        }

        public Task<int> ObtenerTotalAlumnosAsync(string? busqueda) => CrearConsulta(busqueda).CountAsync();

        public async Task<IList<Alumno>> ObtenerAlumnosPaginadosAsync(string? busqueda, int pageNumber, int pageSize)
        {
            return await CrearConsulta(busqueda)
                .OrderByDescending(x => x.FechaDeRegistro)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();
        }

        private IQueryable<Alumno> CrearConsulta(string? busqueda)
        {
            var query = _context.Alumno.Include(x => x.Usuario).AsQueryable();
            if (string.IsNullOrWhiteSpace(busqueda)) return query;

            var terminos = busqueda.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var termino in terminos)
            {
                var texto = termino;
                query = query.Where(a =>
                    (a.Nombres != null && a.Nombres.Contains(texto)) ||
                    (a.Apellidos != null && a.Apellidos.Contains(texto)) ||
                    (a.Carnet != null && a.Carnet.Contains(texto)) ||
                    (a.Email != null && a.Email.Contains(texto)) ||
                    (a.TelefonoPrimario != null && a.TelefonoPrimario.Contains(texto)));
            }
            return query;
        }
    }
}

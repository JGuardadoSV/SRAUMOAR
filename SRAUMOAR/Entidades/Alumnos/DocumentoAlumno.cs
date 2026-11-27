using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SRAUMOAR.Entidades.Alumnos;

public class DocumentoAlumno
{
    public int DocumentoAlumnoId { get; set; }
    public int AlumnoId { get; set; }

    [ForeignKey(nameof(AlumnoId))]
    public virtual Alumno? Alumno { get; set; }

    [Required, StringLength(50)] public string TipoDocumento { get; set; } = string.Empty;
    [Required, StringLength(255)] public string NombreOriginal { get; set; } = string.Empty;
    [Required, StringLength(255)] public string NombreAlmacenado { get; set; } = string.Empty;
    [Required, StringLength(500)] public string RutaRelativa { get; set; } = string.Empty;
    [Required, StringLength(100)] public string ContentType { get; set; } = string.Empty;
    public long TamanoBytes { get; set; }
    public DateTime FechaCarga { get; set; } = DateTime.Now;
    [Required, StringLength(20)] public string Estado { get; set; } = "Pendiente";
    [StringLength(1000)] public string? Observacion { get; set; }
    [StringLength(150)] public string? RevisadoPor { get; set; }
    public DateTime? FechaRevision { get; set; }
}

using System.ComponentModel.DataAnnotations;

namespace SRAUMOAR.Entidades.Generales;

public class Anuncio
{
    public int AnuncioId { get; set; }

    [Required, StringLength(160)]
    public string Titulo { get; set; } = string.Empty;

    [Required]
    public string Contenido { get; set; } = string.Empty;

    [Display(Name = "Inicio")]
    public DateTime FechaInicio { get; set; }

    [Display(Name = "Fin")]
    public DateTime FechaFin { get; set; }

    [Required, StringLength(20)]
    [Display(Name = "Destinatarios")]
    public string Destinatario { get; set; } = "Ambos";

    public bool Activo { get; set; } = true;
    public DateTime FechaCreacion { get; set; } = DateTime.Now;
}

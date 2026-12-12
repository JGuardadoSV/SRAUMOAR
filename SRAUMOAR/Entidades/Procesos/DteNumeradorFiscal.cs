using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SRAUMOAR.Entidades.Procesos;

[Table("DteNumeradoresFiscales")]
public class DteNumeradorFiscal
{
    [Key]
    public int Id { get; set; }

    [Required, StringLength(2)]
    public string AmbienteFiscal { get; set; } = "00";

    public int EjercicioFiscal { get; set; }

    [Required, StringLength(20)]
    public string Alcance { get; set; } = "ESTABLECIMIENTO";

    // En numeración centralizada se utiliza el valor fijo "*".
    [Required, StringLength(20)]
    public string Establecimiento { get; set; } = "M001";

    public long UltimoNumero { get; set; }

    public DateTime UltimaActualizacion { get; set; } = DateTime.UtcNow;
}

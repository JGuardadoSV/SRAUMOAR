using SRAUMOAR.Pages.portal.estudiante;
using Xunit;

namespace SRAUMOAR.Tests;

public class HorarioPortalEstudianteTests
{
    [Theory]
    [InlineData(0, 0, "12:00 AM")]
    [InlineData(8, 5, "8:05 AM")]
    [InlineData(12, 0, "12:00 PM")]
    [InlineData(13, 0, "1:00 PM")]
    [InlineData(23, 59, "11:59 PM")]
    public void UsaDoceHorasConIndicadorAmPm(int hora, int minuto, string esperado)
    {
        Assert.Equal(esperado, IndexModel.Hora(new TimeSpan(hora, minuto, 0)));
    }
}

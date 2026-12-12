using Xunit;
using Ezio.Ilha.Sistema;

namespace EzioHost.Testes;

public class VisibilidadeIlhaTestes
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void So_aparece_quando_nada_a_esconde(bool escondidaPelaBandeja, bool telaCheia, bool esperado)
    {
        Assert.Equal(esperado, VisibilidadeIlha.Visivel(escondidaPelaBandeja, telaCheia));
    }
}

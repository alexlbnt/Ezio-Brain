using EzioHost.Voz;
using Xunit;

namespace EzioHost.Testes;

public class FumacaTestes
{
    [Fact]
    public void Ezio_compila_e_tem_os_comandos_de_voz()
    {
        Assert.Equal("clima", FrasesVoz.Comandos["ezio clima"]);
    }
}

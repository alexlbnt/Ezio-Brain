using Xunit;
using Ezio.Ilha.Sistema;
using Microsoft.Extensions.Time.Testing;

namespace EzioHost.Testes;

public class PoliticaReinicioTestes
{
    private readonly FakeTimeProvider _relogio = new(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Tres_reinicios_por_minuto_e_o_quarto_e_recusado()
    {
        var politica = new PoliticaReinicio(_relogio);

        Assert.True(politica.PodeReiniciar());
        Assert.True(politica.PodeReiniciar());
        Assert.True(politica.PodeReiniciar());
        Assert.False(politica.PodeReiniciar());
    }

    [Fact]
    public void Passado_o_minuto_volta_a_permitir()
    {
        var politica = new PoliticaReinicio(_relogio);
        for (var i = 0; i < 3; i++)
            politica.PodeReiniciar();
        Assert.False(politica.PodeReiniciar());

        _relogio.Advance(TimeSpan.FromSeconds(61));

        Assert.True(politica.PodeReiniciar());
    }
}

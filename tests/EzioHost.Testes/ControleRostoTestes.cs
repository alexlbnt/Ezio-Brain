using Ezio.Contratos;
using EzioHost.Eventos;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace EzioHost.Testes;

public class ControleRostoTestes
{
    private readonly FakeTimeProvider _relogio = new();
    private readonly BarramentoEventos _barramento;
    private readonly ControleRosto _rosto;

    public ControleRostoTestes()
    {
        _barramento = new BarramentoEventos(_relogio);
        _rosto = new ControleRosto(_barramento, _relogio);
    }

    private void Adormecer()
    {
        _relogio.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        _rosto.Verificar();
        Assert.Equal(Humor.Dormindo, _rosto.Atual);
    }

    [Fact]
    public void Erro_e_depois_fala_continua_bravo()
    {
        _rosto.AoErro();
        _rosto.AoFalar();
        Assert.Equal(Humor.Bravo, _rosto.Atual);

        _rosto.AoFimDaFala();
        Assert.Equal(Humor.Normal, _rosto.Atual);
    }

    [Fact]
    public void Pensando_vira_falando()
    {
        _rosto.AoPensar();
        _rosto.AoFalar();
        Assert.Equal(Humor.Falando, _rosto.Atual);
    }

    [Fact]
    public void Dorme_apos_5_minutos_sem_comando()
    {
        _relogio.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        _rosto.Verificar();
        Assert.Equal(Humor.Normal, _rosto.Atual);

        _relogio.Advance(TimeSpan.FromSeconds(2));
        _rosto.Verificar();
        Assert.Equal(Humor.Dormindo, _rosto.Atual);
    }

    [Fact]
    public void Comando_acorda()
    {
        Adormecer();
        _rosto.AoComando();
        Assert.Equal(Humor.Normal, _rosto.Atual);
    }

    [Fact]
    public void Ouvir_volta_ao_humor_anterior()
    {
        Adormecer();
        _rosto.AoOuvir(true);
        Assert.Equal(Humor.Ouvindo, _rosto.Atual);

        _rosto.AoOuvir(false);
        Assert.Equal(Humor.Dormindo, _rosto.Atual);
    }

    [Fact]
    public void Nao_dorme_no_meio_de_uma_fala()
    {
        _rosto.AoFalar();
        _relogio.Advance(TimeSpan.FromMinutes(6));
        _rosto.Verificar();
        Assert.Equal(Humor.Falando, _rosto.Atual);
    }

    [Fact]
    public async Task Publica_so_quando_muda()
    {
        using var assinatura = _barramento.Assinar();
        Assert.IsType<EventoEstado>(await assinatura.Leitor.ReadAsync());

        _rosto.AoFimDaFala();
        _rosto.AoFimDaFala();
        Assert.False(assinatura.Leitor.TryRead(out _));

        _rosto.AoPensar();
        var evento = Assert.IsType<EventoRosto>(await assinatura.Leitor.ReadAsync());
        Assert.Equal(Humor.Pensando, evento.Rosto);
    }
}

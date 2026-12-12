using Xunit;
using Ezio.Contratos;
using Ezio.Ilha.Estado;
using Microsoft.Extensions.Time.Testing;

namespace EzioHost.Testes;

public class EstadoIlhaTestes
{
    private static readonly EstadoCompleto EstadoBase = new(
        Humor.Normal, 10, 4000, new InfoMusica(null, null, false, false), null, null, []);

    private readonly FakeTimeProvider _relogio = new(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));
    private readonly EstadoIlha _ilha;

    public EstadoIlhaTestes() => _ilha = new EstadoIlha(_relogio);

    private void ComEstado() => _ilha.Aplicar(new EventoEstado(EstadoBase));

    private void Resposta()
    {
        _ilha.Aplicar(new EventoComando("ezio clima", "clima"));
        _ilha.Aplicar(new EventoFala("Calor.", TipoFala.Resposta));
    }

    [Fact]
    public void Comeca_desconectada_sem_dados()
    {
        Assert.False(_ilha.Conectado);
        Assert.Null(_ilha.Dados);
        Assert.Null(_ilha.TextoNaPilula);
        Assert.False(_ilha.Aberta);
    }

    [Fact]
    public void Estado_conecta_e_preenche()
    {
        ComEstado();

        Assert.True(_ilha.Conectado);
        Assert.Equal(EstadoBase, _ilha.Dados);
    }

    [Fact]
    public void Eventos_antes_do_estado_sao_ignorados_sem_lancar()
    {
        _ilha.Aplicar(new EventoRosto(Humor.Bravo));
        _ilha.Aplicar(new EventoComando("a", "b"));
        _ilha.Aplicar(new EventoFala("x", TipoFala.Resposta));
        _ilha.Aplicar(new EventoFalaFim());

        Assert.Null(_ilha.Dados);
        Assert.False(_ilha.Aberta);
    }

    [Fact]
    public void Eventos_parciais_atualizam_os_dados()
    {
        ComEstado();
        _ilha.Aplicar(new EventoRosto(Humor.Ouvindo));
        _ilha.Aplicar(new EventoTelemetria(55, 1234));
        _ilha.Aplicar(new EventoMusica(new InfoMusica("A", "B", true, true)));
        _ilha.Aplicar(new EventoClima("30°C"));
        _ilha.Aplicar(new EventoAnotacoes(["um"]));

        var d = _ilha.Dados!;
        Assert.Equal(Humor.Ouvindo, d.Rosto);
        Assert.Equal(55, d.CpuPercentual);
        Assert.Equal(1234, d.RamLivreMb);
        Assert.Equal("B", d.Musica.Titulo);
        Assert.Equal("30°C", d.Clima);
        Assert.Equal(["um"], d.Anotacoes);
    }

    [Fact]
    public void Resposta_abre_no_cartao_conversa()
    {
        ComEstado();
        Resposta();

        Assert.True(_ilha.Aberta);
        Assert.Equal(Cartao.Conversa, _ilha.CartaoAtual);
        Assert.Equal("ezio clima", _ilha.Dados!.Conversa!.FraseOuvida);
        Assert.Equal("Calor.", _ilha.Dados.Conversa.Resposta);
        Assert.Equal("Calor.", _ilha.TextoNaPilula);
    }

    [Fact]
    public void Continuacao_mantem_aberta_e_completa_a_resposta()
    {
        ComEstado();
        Resposta();
        _ilha.Aplicar(new EventoFalaFim());
        _relogio.Advance(TimeSpan.FromSeconds(10)); // passou o prazo de 6 s da primeira frase
        _ilha.Aplicar(new EventoFala("Beba água.", TipoFala.Continuacao));
        _ilha.Tique();

        Assert.True(_ilha.Aberta);
        Assert.Equal("ezio clima", _ilha.Dados!.Conversa!.FraseOuvida);
        Assert.Equal("Calor. Beba água.", _ilha.Dados.Conversa.Resposta);
    }

    [Fact]
    public void Confirmacao_nao_abre()
    {
        ComEstado();
        _ilha.Aplicar(new EventoFala("Chrome.", TipoFala.Confirmacao));

        Assert.False(_ilha.Aberta);
        Assert.Equal("Chrome.", _ilha.TextoNaPilula);
        Assert.Null(_ilha.Dados!.Conversa);
    }

    [Fact]
    public void Fecha_6s_depois_do_fim_da_fala()
    {
        ComEstado();
        Resposta();

        _relogio.Advance(TimeSpan.FromSeconds(30));
        _ilha.Tique();
        Assert.True(_ilha.Aberta);

        _ilha.Aplicar(new EventoFalaFim());
        Assert.Null(_ilha.TextoNaPilula);

        _relogio.Advance(TimeSpan.FromSeconds(5.9));
        _ilha.Tique();
        Assert.True(_ilha.Aberta);

        _relogio.Advance(TimeSpan.FromSeconds(0.2));
        _ilha.Tique();
        Assert.False(_ilha.Aberta);
    }

    [Fact]
    public void Mouse_em_cima_segura_aberta()
    {
        ComEstado();
        Resposta();
        _ilha.Aplicar(new EventoFalaFim());

        _ilha.MouseEntrou();
        _relogio.Advance(TimeSpan.FromSeconds(10));
        _ilha.Tique();
        Assert.True(_ilha.Aberta);

        _ilha.MouseSaiu();
        Assert.False(_ilha.Aberta);
    }

    [Fact]
    public void Mouse_sai_durante_a_fala_nao_fecha()
    {
        ComEstado();
        Resposta();

        _ilha.MouseEntrou();
        _ilha.MouseSaiu();

        Assert.True(_ilha.Aberta);
    }

    [Fact]
    public void Mouse_abre_no_ultimo_cartao()
    {
        ComEstado();
        _ilha.CartaoAtual = Cartao.Musica;

        _ilha.MouseEntrou();

        Assert.True(_ilha.Aberta);
        Assert.Equal(Cartao.Musica, _ilha.CartaoAtual);
    }

    [Fact]
    public void Novo_estado_substitui_dados_e_zera_a_frase_pendente()
    {
        ComEstado();
        _ilha.Aplicar(new EventoComando("frase velha", "x"));

        ComEstado();
        _ilha.Aplicar(new EventoFala("Oi.", TipoFala.Resposta));

        Assert.Null(_ilha.Dados!.Conversa!.FraseOuvida);
    }

    [Fact]
    public void Desconectar_limpa_tudo()
    {
        ComEstado();
        Resposta();

        _ilha.AoDesconectar();

        Assert.False(_ilha.Conectado);
        Assert.Null(_ilha.Dados);
        Assert.Null(_ilha.TextoNaPilula);
    }

    [Fact]
    public void Desconectar_durante_resposta_nao_deixa_aberta_presa()
    {
        ComEstado();
        Resposta();

        _ilha.AoDesconectar();
        _relogio.Advance(TimeSpan.FromSeconds(1));
        _ilha.Tique();

        Assert.False(_ilha.Aberta);
    }

    [Fact]
    public void Cartoes_dao_a_volta()
    {
        _ilha.CartaoAtual = Cartao.Anotacoes;
        _ilha.ProximoCartao();
        Assert.Equal(Cartao.Inicio, _ilha.CartaoAtual);

        _ilha.CartaoAnterior();
        Assert.Equal(Cartao.Anotacoes, _ilha.CartaoAtual);
    }

    [Fact]
    public void Avisa_mudanca_de_Aberta()
    {
        var avisos = new List<string?>();
        _ilha.PropertyChanged += (_, e) => avisos.Add(e.PropertyName);
        ComEstado();
        Resposta();

        Assert.Contains(nameof(EstadoIlha.Aberta), avisos);
    }

    [Fact]
    public void Tique_avisa_Agora_so_quando_o_minuto_muda()
    {
        var avisos = new List<string?>();
        _ilha.PropertyChanged += (_, e) => avisos.Add(e.PropertyName);

        _relogio.Advance(TimeSpan.FromSeconds(30));
        _ilha.Tique();
        Assert.DoesNotContain(nameof(EstadoIlha.Agora), avisos);

        _relogio.Advance(TimeSpan.FromSeconds(30));
        _ilha.Tique();
        Assert.Single(avisos, nameof(EstadoIlha.Agora));
        Assert.Equal(_relogio.GetLocalNow(), _ilha.Agora);
    }
}

using Ezio.Contratos;
using Xunit;

namespace EzioHost.Testes;

public class AcompanhamentoConversaTestes
{
    private static readonly DateTimeOffset Agora = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Resposta_consome_a_frase_pendente()
    {
        var acompanhamento = new AcompanhamentoConversa();
        acompanhamento.AoComando("ezio clima");

        var conversa = acompanhamento.AoFalar("Calor.", TipoFala.Resposta, Agora);

        Assert.Equal(new UltimaConversa("ezio clima", "Calor.", Agora), conversa);
    }

    [Fact]
    public void Resposta_sem_comando_fica_sem_frase()
    {
        var conversa = new AcompanhamentoConversa().AoFalar("Erro.", TipoFala.Resposta, Agora);

        Assert.NotNull(conversa);
        Assert.Null(conversa.FraseOuvida);
    }

    [Fact]
    public void Segunda_resposta_nao_reusa_a_frase()
    {
        var acompanhamento = new AcompanhamentoConversa();
        acompanhamento.AoComando("ezio clima");
        acompanhamento.AoFalar("Calor.", TipoFala.Resposta, Agora);

        var segunda = acompanhamento.AoFalar("Ainda calor.", TipoFala.Resposta, Agora);

        Assert.Null(segunda!.FraseOuvida);
    }

    [Fact]
    public void Confirmacao_nao_gera_conversa_nem_consome_a_frase()
    {
        var acompanhamento = new AcompanhamentoConversa();
        acompanhamento.AoComando("abre o chrome");

        Assert.Null(acompanhamento.AoFalar("Chrome.", TipoFala.Confirmacao, Agora));

        var conversa = acompanhamento.AoFalar("Aberto.", TipoFala.Resposta, Agora);
        Assert.Equal("abre o chrome", conversa!.FraseOuvida);
    }

    [Fact]
    public void Continuacao_acrescenta_a_resposta_e_mantem_a_frase()
    {
        var acompanhamento = new AcompanhamentoConversa();
        acompanhamento.AoComando("como está o tempo");
        acompanhamento.AoFalar("Calor.", TipoFala.Resposta, Agora);

        var conversa = acompanhamento.AoFalar("Leve um guarda-chuva.", TipoFala.Continuacao, Agora.AddSeconds(2));

        Assert.Equal(new UltimaConversa("como está o tempo", "Calor. Leve um guarda-chuva.", Agora), conversa);
    }

    [Fact]
    public void Continuacao_sem_resposta_antes_comeca_uma_conversa()
    {
        var conversa = new AcompanhamentoConversa().AoFalar("Oi.", TipoFala.Continuacao, Agora);

        Assert.Equal(new UltimaConversa(null, "Oi.", Agora), conversa);
    }
}

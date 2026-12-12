using System.Diagnostics;
using Ezio.Contratos;
using EzioHost.Eventos;
using Xunit;

namespace EzioHost.Testes;

public class BarramentoEventosTestes
{
    private static BarramentoEventos Novo() => new(TimeProvider.System);

    [Fact]
    public async Task Assinar_entrega_estado_primeiro()
    {
        var barramento = Novo();
        barramento.Publicar(new EventoClima("31°C"));

        using var assinatura = barramento.Assinar();
        var primeiro = await assinatura.Leitor.ReadAsync();

        var estado = Assert.IsType<EventoEstado>(primeiro);
        Assert.Equal("31°C", estado.Estado.Clima);
    }

    [Fact]
    public void Estado_inicial_e_o_documentado()
    {
        var estado = Novo().Estado;

        Assert.Equal(Humor.Normal, estado.Rosto);
        Assert.Equal(0, estado.CpuPercentual);
        Assert.Equal(0, estado.RamLivreMb);
        Assert.Equal(new InfoMusica(null, null, false, false), estado.Musica);
        Assert.Null(estado.Clima);
        Assert.Null(estado.Conversa);
        Assert.Empty(estado.Anotacoes);
    }

    [Fact]
    public void Eventos_simples_atualizam_o_estado()
    {
        var barramento = Novo();
        barramento.Publicar(new EventoRosto(Humor.Bravo));
        barramento.Publicar(new EventoTelemetria(12, 3400));
        barramento.Publicar(new EventoMusica(new InfoMusica("A", "B", true, true)));
        barramento.Publicar(new EventoAnotacoes(["x", "y"]));

        var estado = barramento.Estado;
        Assert.Equal(Humor.Bravo, estado.Rosto);
        Assert.Equal(12, estado.CpuPercentual);
        Assert.Equal(3400, estado.RamLivreMb);
        Assert.Equal(new InfoMusica("A", "B", true, true), estado.Musica);
        Assert.Equal(["x", "y"], estado.Anotacoes);
    }

    [Fact]
    public void Comando_seguido_de_resposta_forma_a_conversa()
    {
        var barramento = Novo();
        barramento.Publicar(new EventoComando("ezio clima", "clima"));
        barramento.Publicar(new EventoFala("Calor.", TipoFala.Resposta));

        Assert.Equal("ezio clima", barramento.Estado.Conversa!.FraseOuvida);
        Assert.Equal("Calor.", barramento.Estado.Conversa!.Resposta);
    }

    [Fact]
    public void Resposta_sem_comando_fica_sem_frase()
    {
        var barramento = Novo();
        barramento.Publicar(new EventoFala("Erro no ditado.", TipoFala.Resposta));

        Assert.Null(barramento.Estado.Conversa!.FraseOuvida);
    }

    [Fact]
    public void Segunda_resposta_nao_reusa_a_frase()
    {
        var barramento = Novo();
        barramento.Publicar(new EventoComando("ezio clima", "clima"));
        barramento.Publicar(new EventoFala("Calor.", TipoFala.Resposta));
        barramento.Publicar(new EventoFala("Ainda calor.", TipoFala.Resposta));

        Assert.Null(barramento.Estado.Conversa!.FraseOuvida);
        Assert.Equal("Ainda calor.", barramento.Estado.Conversa!.Resposta);
    }

    [Fact]
    public void Confirmacao_nao_muda_conversa()
    {
        var barramento = Novo();
        barramento.Publicar(new EventoComando("abre o chrome", "abrir"));
        barramento.Publicar(new EventoFala("Chrome.", TipoFala.Confirmacao));

        Assert.Null(barramento.Estado.Conversa);
    }

    [Fact]
    public async Task Cliente_lento_nao_trava_e_e_derrubado()
    {
        var barramento = Novo();
        using var assinatura = barramento.Assinar();

        var relogio = Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
            barramento.Publicar(new EventoTelemetria(i % 100, 1000));
        relogio.Stop();

        Assert.True(relogio.Elapsed < TimeSpan.FromSeconds(1));
        await EsvaziarEAguardarFim(assinatura);
    }

    // Completion só termina depois que o leitor consome o que já estava na fila.
    private static async Task EsvaziarEAguardarFim(AssinaturaEventos assinatura)
    {
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        while (await assinatura.Leitor.WaitToReadAsync(limite.Token))
            while (assinatura.Leitor.TryRead(out _)) { }
        await assinatura.Leitor.Completion.WaitAsync(limite.Token);
    }

    [Fact]
    public async Task Cliente_que_le_recebe_na_ordem()
    {
        var barramento = Novo();
        using var assinatura = barramento.Assinar();

        barramento.Publicar(new EventoRosto(Humor.Pensando));
        barramento.Publicar(new EventoRosto(Humor.Falando));

        Assert.IsType<EventoEstado>(await assinatura.Leitor.ReadAsync());
        Assert.Equal(Humor.Pensando, Assert.IsType<EventoRosto>(await assinatura.Leitor.ReadAsync()).Rosto);
        Assert.Equal(Humor.Falando, Assert.IsType<EventoRosto>(await assinatura.Leitor.ReadAsync()).Rosto);
    }

    [Fact]
    public async Task Descartar_a_assinatura_completa_o_leitor_e_para_de_receber()
    {
        var barramento = Novo();
        var assinatura = barramento.Assinar();
        assinatura.Dispose();

        barramento.Publicar(new EventoRosto(Humor.Bravo));

        // Só o snapshot que já estava na fila; o evento publicado depois não chega.
        Assert.IsType<EventoEstado>(await assinatura.Leitor.ReadAsync());
        Assert.False(await assinatura.Leitor.WaitToReadAsync());
        await assinatura.Leitor.Completion.WaitAsync(TimeSpan.FromSeconds(1));
    }
}

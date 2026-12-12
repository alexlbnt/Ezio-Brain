using Ezio.Ilha.Conexao;
using Xunit;

namespace EzioHost.Testes;

public class ClienteEzioTestes
{
    // Porta sem ninguém ouvindo: toda tentativa de conectar falha.
    private static readonly Uri EnderecoInalcancavel = new("ws://127.0.0.1:1/eventos");

    [Fact]
    public async Task Falha_ao_conectar_avisa_desconectado_repetidamente_e_encerra_ao_cancelar()
    {
        var cliente = new ClienteEzio(EnderecoInalcancavel, null, TimeSpan.FromMilliseconds(10));
        var avisos = 0;
        var tres = new TaskCompletionSource();
        cliente.Desconectado += () =>
        {
            if (Interlocked.Increment(ref avisos) == 3)
                tres.TrySetResult();
        };

        using var cts = new CancellationTokenSource();
        var rodando = cliente.RodarAsync(cts.Token);

        await tres.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();
        await rodando.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(avisos >= 3);
    }

    [Fact]
    public async Task Assinante_de_Desconectado_que_lanca_nao_para_o_loop()
    {
        var cliente = new ClienteEzio(EnderecoInalcancavel, null, TimeSpan.FromMilliseconds(10));
        var avisos = 0;
        var dois = new TaskCompletionSource();
        cliente.Desconectado += () =>
        {
            if (Interlocked.Increment(ref avisos) == 2)
                dois.TrySetResult();
            throw new InvalidOperationException("assinante com defeito");
        };

        using var cts = new CancellationTokenSource();
        var rodando = cliente.RodarAsync(cts.Token);

        await dois.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();
        await rodando.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Cancelar_antes_de_rodar_nao_avisa_desconectado()
    {
        var cliente = new ClienteEzio(EnderecoInalcancavel, null, TimeSpan.FromMilliseconds(10));
        var avisou = false;
        cliente.Desconectado += () => avisou = true;

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await cliente.RodarAsync(cts.Token);

        Assert.False(avisou);
    }
}

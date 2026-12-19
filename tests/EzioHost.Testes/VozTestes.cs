using System.Net;
using System.Text;
using EzioHost.Voz;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace EzioHost.Testes;

public class VozTestes
{
    private sealed class SintetizadorFalso(string nome, bool falhar = false) : ISintetizador
    {
        public readonly List<string> Pedidos = [];
        public bool Falhar = falhar;
        public string Nome => nome;

        public Task<byte[]> SintetizarAsync(string texto)
        {
            lock (Pedidos) Pedidos.Add(texto);
            if (Falhar) throw new HttpRequestException("fora do ar");
            return Task.FromResult(Encoding.UTF8.GetBytes($"{nome}:{texto}"));
        }
    }

    private static string Texto(byte[] audio) => Encoding.UTF8.GetString(audio);

    [Fact]
    public async Task Usa_a_principal_quando_ela_funciona()
    {
        var azure = new SintetizadorFalso("azure");
        var windows = new SintetizadorFalso("windows");

        var audio = await new VozEzio(azure, windows, new FakeTimeProvider()).ObterAudioAsync("oi");

        Assert.Equal("azure:oi", Texto(audio));
        Assert.Empty(windows.Pedidos);
    }

    [Fact]
    public async Task Sem_principal_usa_a_do_windows()
    {
        var audio = await new VozEzio(null, new SintetizadorFalso("windows"), new FakeTimeProvider()).ObterAudioAsync("oi");

        Assert.Equal("windows:oi", Texto(audio));
    }

    [Fact]
    public async Task Falha_da_principal_cai_na_reserva_e_descansa()
    {
        var azure = new SintetizadorFalso("azure", falhar: true);
        var relogio = new FakeTimeProvider();
        var voz = new VozEzio(azure, new SintetizadorFalso("windows"), relogio);

        Assert.Equal("windows:um", Texto(await voz.ObterAudioAsync("um")));
        Assert.Equal("windows:dois", Texto(await voz.ObterAudioAsync("dois")));
        Assert.Single(azure.Pedidos); // durante o descanso nem tenta

        azure.Falhar = false;
        relogio.Advance(VozEzio.Descanso);
        Assert.Equal("azure:três", Texto(await voz.ObterAudioAsync("três")));
    }

    [Fact]
    public async Task Frase_preparada_nao_e_gerada_de_novo()
    {
        var azure = new SintetizadorFalso("azure");
        var voz = new VozEzio(azure, new SintetizadorFalso("windows"), new FakeTimeProvider());

        voz.Preparar("Beba água.");
        voz.Preparar("Beba água.");
        var audio = await voz.ObterAudioAsync("Beba água.");

        Assert.Equal("azure:Beba água.", Texto(audio));
        Assert.Single(azure.Pedidos);
    }

    // ---------- Azure Speech contra uma API falsa ----------

    private sealed class ApiFalsa(HttpStatusCode status) : HttpMessageHandler
    {
        public HttpRequestMessage? Requisicao;
        public string? Corpo;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requisicao = request;
            Corpo = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new ByteArrayContent([1, 2, 3]) };
        }
    }

    [Fact]
    public async Task Azure_envia_ssml_com_voz_velocidade_e_texto_escapado()
    {
        var api = new ApiFalsa(HttpStatusCode.OK);
        var azure = new SintetizadorAzure(new HttpClient(api), "chave-teste", "BrazilSouth");

        var audio = await azure.SintetizarAsync("Tom & Jerry <3");

        Assert.Equal([1, 2, 3], audio);
        Assert.Equal("https://brazilsouth.tts.speech.microsoft.com/cognitiveservices/v1", api.Requisicao!.RequestUri!.ToString());
        Assert.Equal("chave-teste", api.Requisicao.Headers.GetValues("Ocp-Apim-Subscription-Key").Single());
        Assert.Equal("riff-24khz-16bit-mono-pcm", api.Requisicao.Headers.GetValues("X-Microsoft-OutputFormat").Single());
        Assert.Contains("name='pt-BR-AntonioNeural'", api.Corpo);
        Assert.Contains("rate='+10%'", api.Corpo);
        Assert.Contains("Tom &amp; Jerry &lt;3", api.Corpo);
    }

    [Fact]
    public async Task Azure_chave_invalida_lanca()
    {
        var azure = new SintetizadorAzure(new HttpClient(new ApiFalsa(HttpStatusCode.Unauthorized)), "ruim", "brazilsouth");

        var erro = await Assert.ThrowsAsync<HttpRequestException>(() => azure.SintetizarAsync("oi"));
        Assert.Contains("chave ou região", erro.Message);
    }

    [Fact]
    public async Task Voz_do_windows_gera_wav()
    {
        var audio = await new SintetizadorWindows().SintetizarAsync("teste");

        Assert.Equal("RIFF", Encoding.ASCII.GetString(audio, 0, 4));
    }
}

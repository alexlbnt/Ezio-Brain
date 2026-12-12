using System.Net;
using EzioHost.Servicos;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace EzioHost.Testes;

public class ClimaTestes
{
    private sealed class ManipuladorFalso : HttpMessageHandler
    {
        public int Chamadas;
        public bool Falhar;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Chamadas++;
            if (Falhar) throw new HttpRequestException("sem rede");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"current_weather\":{\"temperature\":31.2}}")
            });
        }
    }

    [Fact]
    public async Task Duas_chamadas_em_14_min_fazem_uma_requisicao()
    {
        var manipulador = new ManipuladorFalso();
        var relogio = new FakeTimeProvider();
        var clima = new Clima(new HttpClient(manipulador), relogio);

        Assert.Equal("31,2°C", await clima.TemperaturaGoianiaAsync());
        relogio.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal("31,2°C", await clima.TemperaturaGoianiaAsync());

        Assert.Equal(1, manipulador.Chamadas);
    }

    [Fact]
    public async Task Apos_16_min_consulta_de_novo()
    {
        var manipulador = new ManipuladorFalso();
        var relogio = new FakeTimeProvider();
        var clima = new Clima(new HttpClient(manipulador), relogio);

        await clima.TemperaturaGoianiaAsync();
        relogio.Advance(TimeSpan.FromMinutes(16));
        await clima.TemperaturaGoianiaAsync();

        Assert.Equal(2, manipulador.Chamadas);
    }

    [Fact]
    public async Task Falha_nao_fica_em_cache()
    {
        var manipulador = new ManipuladorFalso { Falhar = true };
        var clima = new Clima(new HttpClient(manipulador), new FakeTimeProvider());

        Assert.Equal("sem dados", await clima.TemperaturaGoianiaAsync());
        manipulador.Falhar = false;
        Assert.Equal("31,2°C", await clima.TemperaturaGoianiaAsync());

        Assert.Equal(2, manipulador.Chamadas);
    }
}

using System.Diagnostics;
using System.Net.Http;

namespace Ezio.Ilha.Conexao;

// Botões ⏮ ⏯ ⏭ da ilha (e o do microfone, via ControleMicrofone): usam a mesma API do relógio, com o mesmo token.
public sealed class ControleMusica
{
    private static readonly Uri Api = new("http://localhost:5000/api/");

    private readonly HttpClient _http = new() { BaseAddress = Api, Timeout = TimeSpan.FromSeconds(3) };
    private readonly string? _token;

    public ControleMusica(string? token) => _token = token;

    /// acao: a rota da API ("anterior", "playpause", "next", "microfone/mudo"...). Nunca lança: um clique que falha não pode derrubar a ilha.
    public async Task EnviarAsync(string acao)
    {
        try
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Post, acao);
            if (!string.IsNullOrEmpty(_token))
                pedido.Headers.Add("X-Ezio-Token", _token);

            using var resposta = await _http.SendAsync(pedido).ConfigureAwait(false);
            if (!resposta.IsSuccessStatusCode)
                Debug.WriteLine($"[ilha] música '{acao}' recusada: {(int)resposta.StatusCode}");
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[ilha] música '{acao}' falhou: {e.Message}");
        }
    }
}

using System.Media;
using System.Net;
using System.Security;
using System.Speech.Synthesis;
using System.Text;

namespace EzioHost.Voz;

/// <summary>Transforma texto em áudio WAV. Lança exceção quando não consegue.</summary>
public interface ISintetizador
{
    string Nome { get; }
    Task<byte[]> SintetizarAsync(string texto);
}

/// <summary>Voz neural da Microsoft pela API REST do Azure Speech (sem SDK).</summary>
public sealed class SintetizadorAzure : ISintetizador
{
    public const string VozPadrao = "pt-BR-AntonioNeural";
    public const string VelocidadePadrao = "+10%";

    private readonly HttpClient _http;
    private readonly string _chave;
    private readonly string _url;
    private readonly string _voz;
    private readonly string _velocidade;

    public SintetizadorAzure(HttpClient http, string chave, string regiao, string? voz = null, string? velocidade = null)
    {
        _http = http;
        _chave = chave;
        _url = $"https://{regiao.Trim().ToLowerInvariant()}.tts.speech.microsoft.com/cognitiveservices/v1";
        _voz = string.IsNullOrWhiteSpace(voz) ? VozPadrao : voz;
        _velocidade = string.IsNullOrWhiteSpace(velocidade) ? VelocidadePadrao : velocidade;
    }

    public string Nome => $"Azure ({_voz})";

    public async Task<byte[]> SintetizarAsync(string texto)
    {
        string ssml =
            $"<speak version='1.0' xml:lang='pt-BR'><voice name='{SecurityElement.Escape(_voz)}'>" +
            $"<prosody rate='{SecurityElement.Escape(_velocidade)}'>{SecurityElement.Escape(texto)}</prosody></voice></speak>";

        using var requisicao = new HttpRequestMessage(HttpMethod.Post, _url)
        {
            Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml"),
        };
        requisicao.Headers.Add("Ocp-Apim-Subscription-Key", _chave);
        requisicao.Headers.Add("X-Microsoft-OutputFormat", "riff-24khz-16bit-mono-pcm");
        requisicao.Headers.UserAgent.ParseAdd("Ezio");

        using var resposta = await _http.SendAsync(requisicao);
        if (!resposta.IsSuccessStatusCode)
        {
            string motivo = resposta.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "chave ou região inválida",
                HttpStatusCode.TooManyRequests => "limite de uso",
                _ => $"HTTP {(int)resposta.StatusCode}",
            };
            throw new HttpRequestException($"Azure Speech recusou: {motivo}.");
        }
        return await resposta.Content.ReadAsByteArrayAsync();
    }
}

/// <summary>A voz do próprio Windows (SAPI), preferindo a masculina "Daniel" em pt-BR. Funciona offline.</summary>
public sealed class SintetizadorWindows : ISintetizador
{
    public string Nome => "Windows";

    public Task<byte[]> SintetizarAsync(string texto) => Task.Run(() =>
    {
        using var synth = new SpeechSynthesizer();
        using var wav = new MemoryStream();
        synth.SetOutputToWaveStream(wav);
        synth.Rate = 2; // voz acelerada

        var vozes = synth.GetInstalledVoices().Select(v => v.VoiceInfo).OfType<VoiceInfo>().ToList();
        var voz = vozes.FirstOrDefault(v => v.Name?.Contains("Daniel") == true)
               ?? vozes.FirstOrDefault(v => v.Culture?.Name == "pt-BR" && v.Gender == VoiceGender.Male);
        if (voz?.Name != null) synth.SelectVoice(voz.Name);

        synth.Speak(texto);
        return wav.ToArray();
    });
}

/// <summary>Toca um WAV na saída de áudio padrão e só retorna quando acabar.</summary>
public static class ReprodutorAudio
{
    public static Task TocarAsync(byte[] wav) => Task.Run(() =>
    {
        using var fluxo = new MemoryStream(wav);
        using var player = new SoundPlayer(fluxo);
        player.PlaySync();
    });
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Globalization;
using Windows.Media.SpeechRecognition;
using System.Speech.Synthesis;   
using System.Threading;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Net.Http;
using System.IO; 

var builder = WebApplication.CreateBuilder(args);
// User-secrets em qualquer ambiente: é um app pessoal que roda local (inclusive com --no-launch-profile).
builder.Configuration.AddUserSecrets(typeof(Program).Assembly, optional: true);
var app = builder.Build();

app.Urls.Add("http://0.0.0.0:5000");

// ====================================================================================
//                          CONFIGURAÇÃO
// ====================================================================================

// A chave NUNCA fica no código. Ordem de leitura: user-secrets / appsettings ("Gemini:ApiKey"),
// variável de ambiente Gemini__ApiKey ou GEMINI_API_KEY.
//   dotnet user-secrets set "Gemini:ApiKey" "<sua-chave>"
string? geminiApiKey = builder.Configuration["Gemini:ApiKey"] ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY");
// O gemini-2.5-flash não está mais disponível para chaves novas. Para trocar: user-secrets "Gemini:Model".
string AI_MODEL = builder.Configuration["Gemini:Model"] ?? "gemini-3.5-flash-lite";
string AI_URL = $"https://generativelanguage.googleapis.com/v1beta/models/{AI_MODEL}:generateContent";

if (string.IsNullOrWhiteSpace(geminiApiKey))
    Console.WriteLine("[EZIO] AVISO: chave do Gemini não configurada. Rode: dotnet user-secrets set \"Gemini:ApiKey\" \"<sua-chave>\"");

// Token que o relógio (ESP8266) envia no header X-Ezio-Token. Sem token configurado a API
// continua aberta (compatível com o firmware atual), mas com aviso no console.
//   dotnet user-secrets set "Ezio:ApiToken" "<um-segredo-qualquer>"
string? apiToken = builder.Configuration["Ezio:ApiToken"] ?? Environment.GetEnvironmentVariable("EZIO_API_TOKEN");
if (string.IsNullOrWhiteSpace(apiToken))
    Console.WriteLine("[EZIO] AVISO: API sem token; qualquer aparelho da rede pode usá-la. Rode: dotnet user-secrets set \"Ezio:ApiToken\" \"<segredo>\"");

// Um HttpClient só, reaproveitado (criar um por chamada esgota sockets com o tempo).
var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

string caminhoMemoria =Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "ezio_memoria.txt");

// ================= SENSORES =================
var cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
var ramCounter = new PerformanceCounter("Memory", "Available MBytes");
cpuCounter.NextValue(); 

var lastVoiceInteraction = DateTime.MinValue; 

// ================= FERRAMENTAS WINDOWS =================
[DllImport("user32.dll")] static extern bool LockWorkStation();
[DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);

const int VK_VOLUME_MUTE = 0xAD;
const int VK_VOLUME_UP = 0xAF;
const int VK_VOLUME_DOWN = 0xAE;
const int VK_MEDIA_NEXT_TRACK = 0xB0;
const int VK_MEDIA_PLAY_PAUSE = 0xB3;
const int KEYEVENTF_KEYUP = 0x0002;

// ====================================================================================
//                          NOVA FUNÇÃO: LER SPOTIFY (BLINDADA)
// ====================================================================================
string GetSpotifyTrack()
{
    try 
    {
        // Método 1: Busca direta pelo processo Spotify com título de janela
        var spotifyProc = Process.GetProcessesByName("Spotify")
                                 .FirstOrDefault(p => !string.IsNullOrEmpty(p.MainWindowTitle));

        if (spotifyProc != null)
        {
            string title = spotifyProc.MainWindowTitle;
            // Se o título tem um traço (Ex: "Queen - Bohemian Rhapsody"), é música.
            // Se for só "Spotify" ou "Spotify Free", está pausado.
            if (title.Contains("-")) 
            {
                return title; 
            }
            return "Spotify Pausado";
        }

        // Método 2 (Backup): Varredura geral (caso o nome do processo seja diferente)
        foreach (var p in Process.GetProcesses())
        {
            if (!string.IsNullOrEmpty(p.MainWindowTitle))
            {
                // Títulos de música geralmente têm " - " e o processo costuma ter "spotify" no nome
                if (p.MainWindowTitle.Contains("-") && 
                   (p.ProcessName.ToLower().Contains("spotify")))
                {
                    return p.MainWindowTitle;
                }
            }
        }
    } 
    catch {}
    
    return "Nenhuma Música";
}

// ====================================================================================
//                                 OUVIDO DO EZIO
// ====================================================================================
// Usa o reconhecedor de fala do Windows (WinRT), que funciona offline em pt-BR para
// os comandos. O ditado das anotações exige o "Reconhecimento de fala online" ligado
// em Configurações > Privacidade e segurança > Fala.

// Frase falada -> comando interno. O reconhecedor só aceita exatamente estas frases.
var comandosVoz = new Dictionary<string, string>
{
    // --- COMANDOS DE INÍCIO ---
    ["ezio acordar"] = "acordar",
    ["ezio acorda"] = "acordar",
    ["ezio acorde"] = "acordar",
    ["acorda ezio"] = "acordar",
    ["ezio bom dia"] = "acordar",
    ["ezio inicializar"] = "acordar",
    ["ezio sistema online"] = "acordar",
    ["ezio protocolo alfa"] = "acordar",

    // --- COMANDOS PADRÃO ---
    ["ezio bloquear sistema"] = "bloquear",
    ["ezio status"] = "status",
    ["ezio clima"] = "clima",
    ["ezio fazer anotação"] = "anotar",
    ["ezio ler anotações"] = "ler_notas",
    ["ezio limpar anotações"] = "limpar_notas",
    ["ezio ler isso"] = "ler_clipboard",
    ["ezio silêncio"] = "mudo",
    ["ezio aumentar volume"] = "volume_mais",
    ["ezio diminuir volume"] = "volume_menos",
    ["ezio próxima música"] = "proxima",
    ["ezio parar música"] = "play_pause",
    ["ezio tocar música"] = "play_pause",
    ["ezio abrir chrome"] = "abrir_chrome",
    ["ezio abrir spotify"] = "abrir_spotify",
    ["ezio abrir vs code"] = "abrir_code",
    ["ezio abrir calculadora"] = "abrir_calculadora",
    ["ezio quem é você"] = "quem_sou",
};

const uint HRESULT_PRIVACIDADE_FALA_RECUSADA = 0x80045509;
const uint HRESULT_SEM_MICROFONE = 0xC00DABE0;

SpeechRecognizer? reconhecedorComandos = null; // mantido aqui para não ser coletado pelo GC
bool ouvidoPausado = false;                     // true enquanto o ditado usa o microfone
bool debugVoz = Environment.GetEnvironmentVariable("EZIO_DEBUG_VOZ") == "1";

string DescreverErroFala(Exception ex) => (uint)ex.HResult switch
{
    HRESULT_PRIVACIDADE_FALA_RECUSADA => "o reconhecimento de fala online está desligado nas configurações de privacidade do Windows.",
    HRESULT_SEM_MICROFONE => "nenhum microfone encontrado.",
    _ when ex is UnauthorizedAccessException => "o Windows bloqueou o acesso ao microfone (Privacidade > Microfone > permitir apps da área de trabalho).",
    _ => ex.Message
};

async Task IniciarOuvido()
{
    try
    {
        var rec = new SpeechRecognizer(new Language("pt-BR"));
        rec.Constraints.Add(new SpeechRecognitionListConstraint(comandosVoz.Keys, "comandos"));

        var compilacao = await rec.CompileConstraintsAsync();
        if (compilacao.Status != SpeechRecognitionResultStatus.Success)
        {
            Console.WriteLine($"ERRO CRÍTICO: não consegui preparar os comandos de voz ({compilacao.Status}).");
            return;
        }

        // Sem isso a sessão contínua encerra sozinha após um período de silêncio.
        rec.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromDays(1);

        // Com ruído ambiente o reconhecedor pode nunca detectar o fim da fala e ficar preso.
        // Os tempos ficam no padrão (encurtá-los cortava as frases); o vigia abaixo resolve o travamento.
        var estadoVoz = SpeechRecognizerState.Idle;
        var ultimaMudancaVoz = DateTime.Now;

        rec.StateChanged += (s, e) =>
        {
            estadoVoz = e.State;
            ultimaMudancaVoz = DateTime.Now;
            if (debugVoz) Console.WriteLine($"[VOZ] Estado: {e.State}");
        };

        // Diagnóstico: defina EZIO_DEBUG_VOZ=1 para ver o que o reconhecedor está captando.
        if (debugVoz)
            rec.HypothesisGenerated += (s, e) => Console.WriteLine($"[VOZ] Ouvindo: '{e.Hypothesis.Text}'");

        // Vigia: se ficar "ouvindo" por mais de 8 s sem concluir nada, cancela a sessão;
        // o evento Completed abaixo reinicia a escuta.
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(2000);
                bool presoOuvindo = estadoVoz is SpeechRecognizerState.SoundStarted or SpeechRecognizerState.SpeechDetected;
                if (ouvidoPausado || !presoOuvindo || (DateTime.Now - ultimaMudancaVoz).TotalSeconds < 8) continue;

                Console.WriteLine("[EZIO] Escuta travada (ruído contínuo?). Reiniciando...");
                ultimaMudancaVoz = DateTime.Now;
                try { await rec.ContinuousRecognitionSession.CancelAsync(); }
                catch (Exception ex) { Console.WriteLine($"[EZIO] Falha ao reiniciar a escuta: {ex.Message}"); }
            }
        });

        rec.ContinuousRecognitionSession.ResultGenerated += async (s, e) =>
        {
            ultimaMudancaVoz = DateTime.Now;
            try { await ProcessarComando(e.Result); }
            catch (Exception ex) { Console.WriteLine($"[EZIO] Erro ao executar comando: {ex.Message}"); }
        };

        rec.ContinuousRecognitionSession.Completed += async (s, e) =>
        {
            if (ouvidoPausado) return; // parada intencional para o ditado
            Console.WriteLine($"[EZIO] Escuta encerrada ({e.Status}). Reiniciando...");
            await Task.Delay(1000);
            try { await rec.ContinuousRecognitionSession.StartAsync(); }
            catch (Exception ex) { Console.WriteLine($"ERRO CRÍTICO: não consegui voltar a ouvir: {DescreverErroFala(ex)}"); }
        };

        reconhecedorComandos = rec;
        await rec.ContinuousRecognitionSession.StartAsync();

        Console.WriteLine("===========================================");
        Console.WriteLine("                EZIO ONLINE                ");
        Console.WriteLine("             Diga: 'Ezio acordar'          ");
        Console.WriteLine("===========================================");
    }
    catch (Exception ex) { Console.WriteLine($"ERRO CRÍTICO: {DescreverErroFala(ex)}"); }
}

async Task ProcessarComando(SpeechRecognitionResult resultado)
{
    if (debugVoz) Console.WriteLine($"[VOZ] Resultado: '{resultado.Text}' status={resultado.Status} confiança={resultado.Confidence} ({resultado.RawConfidence:F2})");
    if (resultado.Status != SpeechRecognitionResultStatus.Success) return;
    if (resultado.Confidence is SpeechRecognitionConfidence.Rejected or SpeechRecognitionConfidence.Low) return;
    if (!comandosVoz.TryGetValue(resultado.Text.ToLowerInvariant(), out var comando)) return;

    lastVoiceInteraction = DateTime.Now;
    Console.WriteLine($"[EZIO] Comando: '{resultado.Text}' ({resultado.Confidence})");

    switch (comando)
    {
        case "acordar":
        {
            var now = DateTime.Now;
            var cpu = (int)cpuCounter.NextValue();
            string dadosClima = await PegarClimaGoiania();

            string prompt = $@"
                O Alex acordou o sistema às {now:HH:mm}.
                Status: CPU {cpu}%. Clima Goiânia: {dadosClima}.
                Instrução: Aja como JARVIS. Seja fluido, natural e levemente sarcástico.
              ";

            Responder(await PerguntarAoGemini(prompt));
            break;
        }
        case "clima":
        {
            string dadosClima = await PegarClimaGoiania();
            Responder(await PerguntarAoGemini($"O usuário quer saber do tempo (Goiânia: {dadosClima}). Fale de forma descontraída."));
            break;
        }
        case "ler_clipboard":
        {
            string conteudo = PegarTextoClipboard();
            if (string.IsNullOrWhiteSpace(conteudo)) { Responder("Nada copiado."); break; }
            if (conteudo.Length > 2000) conteudo = conteudo.Substring(0, 2000);
            Responder(await PerguntarAoGemini($"Resuma este texto de forma coloquial e fluida em Português: '{conteudo}'"));
            break;
        }
        case "anotar":
            // Roda fora do evento do reconhecedor, porque o ditado precisa parar a sessão de comandos.
            _ = Task.Run(Ditar);
            break;
        case "ler_notas":
        {
            string notas = File.Exists(caminhoMemoria) ? File.ReadAllText(caminhoMemoria) : "";
            if (string.IsNullOrWhiteSpace(notas)) Responder("Vazio.");
            else Responder(await PerguntarAoGemini($"Leia essas notas de forma natural, como uma conversa: '{notas}'"));
            break;
        }
        case "limpar_notas": File.WriteAllText(caminhoMemoria, ""); Responder("Limpo."); break;
        case "status":
        {
            var cpu = (int)cpuCounter.NextValue();
            Responder(await PerguntarAoGemini($"CPU {cpu}%. Dê um status report rápido e fluido."));
            break;
        }
        case "bloquear": Responder("Iniciando bloqueio."); LockWorkStation(); break;
        case "quem_sou": Responder(await PerguntarAoGemini("Quem é você? Responda curto e natural.")); break;

        // RÁPIDOS
        case "volume_mais": for (int i = 0; i < 5; i++) keybd_event(VK_VOLUME_UP, 0, 0, 0); break;
        case "volume_menos": for (int i = 0; i < 5; i++) keybd_event(VK_VOLUME_DOWN, 0, 0, 0); break;
        case "proxima": keybd_event(VK_MEDIA_NEXT_TRACK, 0, 0, 0); keybd_event(VK_MEDIA_NEXT_TRACK, 0, KEYEVENTF_KEYUP, 0); break;
        case "play_pause": keybd_event(VK_MEDIA_PLAY_PAUSE, 0, 0, 0); keybd_event(VK_MEDIA_PLAY_PAUSE, 0, KEYEVENTF_KEYUP, 0); break;
        case "mudo": keybd_event(VK_VOLUME_MUTE, 0, 0, 0); keybd_event(VK_VOLUME_MUTE, 0, KEYEVENTF_KEYUP, 0); break;
        case "abrir_chrome": Responder("Chrome."); Process.Start("explorer", "chrome.exe"); break;
        case "abrir_spotify": Responder("Spotify."); Process.Start("explorer", "spotify.exe"); break;
        case "abrir_code": Responder("VS Code."); try { Process.Start("explorer", "code"); } catch { } break;
        case "abrir_calculadora": Process.Start("calc.exe"); break;
    }
}

async Task Ditar()
{
    var rec = reconhecedorComandos;
    if (rec == null) return;

    ouvidoPausado = true;
    try
    {
        await rec.ContinuousRecognitionSession.StopAsync();
        await FalarAsync("Pode ditar.");

        using var ditado = new SpeechRecognizer(new Language("pt-BR"));
        ditado.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "ditado"));
        ditado.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(8);
        ditado.Timeouts.EndSilenceTimeout = TimeSpan.FromSeconds(1.5);

        var compilacao = await ditado.CompileConstraintsAsync();
        if (compilacao.Status != SpeechRecognitionResultStatus.Success)
        {
            Console.WriteLine($"[EZIO] Ditado indisponível ({compilacao.Status}).");
            Responder("Não consegui preparar o ditado.");
            return;
        }

        var resultado = await ditado.RecognizeAsync();
        if (resultado.Status == SpeechRecognitionResultStatus.Success && !string.IsNullOrWhiteSpace(resultado.Text))
        {
            File.AppendAllText(caminhoMemoria, $"- {resultado.Text} ({DateTime.Now:dd/MM HH:mm})\n");
            Console.WriteLine($"[EZIO] Anotado: '{resultado.Text}'");
            Responder("Anotado.");
        }
        else Responder("Não entendi a anotação.");
    }
    catch (Exception ex) when ((uint)ex.HResult == HRESULT_PRIVACIDADE_FALA_RECUSADA)
    {
        Console.WriteLine($"[EZIO] Ditado bloqueado: {DescreverErroFala(ex)}");
        Responder("Para anotar, ligue o reconhecimento de fala online nas configurações de privacidade do Windows.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[EZIO] Erro no ditado: {DescreverErroFala(ex)}");
        Responder("Erro no ditado.");
    }
    finally
    {
        ouvidoPausado = false;
        try { await rec.ContinuousRecognitionSession.StartAsync(); }
        catch (Exception ex) { Console.WriteLine($"ERRO CRÍTICO: não consegui voltar a ouvir: {DescreverErroFala(ex)}"); }
    }
}

_ = IniciarOuvido();

async Task<string> PegarClimaGoiania()
{
    try 
    {
        string url = "https://api.open-meteo.com/v1/forecast?latitude=-16.6869&longitude=-49.2648&current_weather=true";
        var json = await http.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        var current = doc.RootElement.GetProperty("current_weather");
        double temp = current.GetProperty("temperature").GetDouble();
        return $"{temp}°C";
    }
    catch (Exception ex) { Console.WriteLine($"[CLIMA] Falha: {ex.Message}"); return "sem dados"; }
}

string PegarTextoClipboard()
{
    try {
        var psi = new ProcessStartInfo { FileName = "powershell", Arguments = "-NoProfile -Command \"Get-Clipboard | Out-String\"", RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var process = Process.Start(psi);
        if (process == null) return "";
        var leitura = process.StandardOutput.ReadToEndAsync(); // ler antes de esperar evita travar com textos grandes
        if (!process.WaitForExit(3000)) { process.Kill(); return ""; }
        return leitura.Result.Trim();
    } catch (Exception ex) { Console.WriteLine($"[CLIPBOARD] Falha: {ex.Message}"); return ""; }
}

async Task<string> PerguntarAoGemini(string promptDoUsuario)
{
    if (string.IsNullOrWhiteSpace(geminiApiKey))
    {
        Console.WriteLine("[GEMINI] Chave não configurada.");
        return "Minha chave do Gemini não está configurada.";
    }
    try {
        string promptFinal = @"SYSTEM: Você é o Ezio, IA do Alex. Responda em Português do Brasil. Fale de forma FLUIDA, como uma pessoa real, não como um robô. Use frases curtas. Não use asteriscos.";

        var requestData = new { contents = new[] { new { parts = new[] { new { text = $"{promptFinal}\nCONTEXTO: {promptDoUsuario}" } } } } };
        using var request = new HttpRequestMessage(HttpMethod.Post, AI_URL)
        {
            Content = new StringContent(JsonSerializer.Serialize(requestData), Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-goog-api-key", geminiApiKey); // no header, não na URL
        using var response = await http.SendAsync(request);
        string corpo = await response.Content.ReadAsStringAsync();

        if (response.IsSuccessStatusCode) {
            using var doc = JsonDocument.Parse(corpo);
            if (doc.RootElement.TryGetProperty("candidates", out var candidates)
                && candidates.GetArrayLength() > 0
                && candidates[0].TryGetProperty("content", out var content)
                && content.TryGetProperty("parts", out var parts)
                && parts.GetArrayLength() > 0)
            {
                string? texto = parts[0].GetProperty("text").GetString();
                if (!string.IsNullOrWhiteSpace(texto))
                {
                    Console.WriteLine($"[GEMINI] OK ({AI_MODEL}): {texto.Trim()}");
                    return texto;
                }
            }
            Console.WriteLine($"[GEMINI] Resposta sem texto (possível bloqueio de conteúdo): {corpo}");
            return "Não consegui formular uma resposta.";
        }

        Console.WriteLine($"[GEMINI] HTTP {(int)response.StatusCode}: {ExtrairErroGemini(corpo)}");
        if ((int)response.StatusCode == 429) return "Estou processando muita informação. Aguarde.";
        if (corpo.Contains("API_KEY_INVALID") || response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            return "Minha chave do Gemini é inválida.";
        return "O Gemini retornou um erro.";
    }
    catch (TaskCanceledException) { Console.WriteLine("[GEMINI] Tempo esgotado."); return "O Gemini demorou demais para responder."; }
    catch (HttpRequestException ex) { Console.WriteLine($"[GEMINI] Falha de rede: {ex.Message}"); return "Erro de conexão."; }
    catch (Exception ex) { Console.WriteLine($"[GEMINI] Erro inesperado: {ex.Message}"); return "Erro ao falar com o Gemini."; }
}

string ExtrairErroGemini(string corpo)
{
    try {
        using var doc = JsonDocument.Parse(corpo);
        return doc.RootElement.GetProperty("error").GetProperty("message").GetString() ?? corpo;
    } catch { return corpo; }
}

Task FalarAsync(string texto)
{
    return Task.Run(() => {
        try {
            using var synth = new SpeechSynthesizer();
            synth.SetOutputToDefaultAudioDevice();
            
            synth.Rate = 2; // Voz Acelerada

            var vozes = synth.GetInstalledVoices();
            var voz = vozes.FirstOrDefault(v => v.VoiceInfo.Name.Contains("Daniel")) ?? vozes.FirstOrDefault(v => v.VoiceInfo.Culture.Name == "pt-BR" && v.VoiceInfo.Gender == VoiceGender.Male);
            if (voz != null) synth.SelectVoice(voz.VoiceInfo.Name);
            
            synth.Speak(texto);
        } catch (Exception ex) { Console.WriteLine($"[VOZ] Falha ao falar: {ex.Message}"); }
    });
}

void Responder(string texto) => _ = FalarAsync(texto);

// ====================================================================================
//                          APIS PARA O RELÓGIO (ARDUINO)
// ====================================================================================

var api = app.MapGroup("/api");
api.AddEndpointFilter(async (ctx, next) =>
{
    if (string.IsNullOrWhiteSpace(apiToken)) return await next(ctx);
    string? recebido = ctx.HttpContext.Request.Headers["X-Ezio-Token"];
    bool ok = recebido != null && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(recebido), Encoding.UTF8.GetBytes(apiToken));
    return ok ? await next(ctx) : Results.Unauthorized();
});

api.MapGet("/status", () =>
{
    // Verifica se houve interação nos últimos 10 segundos
    bool active = (DateTime.Now - lastVoiceInteraction).TotalSeconds < 10;
    
    // Pega a música atual
    string song = GetSpotifyTrack();

    return Results.Json(new { 
        cpu_usage = (int)cpuCounter.NextValue(), 
        ram_free_mb = (int)ramCounter.NextValue(), 
        uptime = DateTime.Now.ToString("HH:mm:ss"),
        interaction_active = active,
        current_song = song // <--- ENVIADO PRO RELÓGIO
    });
});

// Endpoint para passar música pelo relógio
api.MapPost("/next", () => {
    keybd_event(VK_MEDIA_NEXT_TRACK, 0, 0, 0);
    keybd_event(VK_MEDIA_NEXT_TRACK, 0, KEYEVENTF_KEYUP, 0);
    return Results.Ok();
});

// Endpoint para Play/Pause
api.MapPost("/playpause", () => {
    keybd_event(VK_MEDIA_PLAY_PAUSE, 0, 0, 0);
    keybd_event(VK_MEDIA_PLAY_PAUSE, 0, KEYEVENTF_KEYUP, 0);
    return Results.Ok();
});

app.Run();
using Ezio.Contratos;
using EzioHost;
using EzioHost.Api;
using EzioHost.Eventos;
using EzioHost.Servicos;
using EzioHost.Sistema;
using EzioHost.Voz;

// A ilha inicia o núcleo a partir de outra pasta; a raiz de conteúdo fixa na do executável
// mantém os appsettings*.json sendo encontrados independente do diretório de trabalho.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
// User-secrets em qualquer ambiente: é um app pessoal que roda local (inclusive com --no-launch-profile).
builder.Configuration.AddUserSecrets(typeof(Program).Assembly, optional: true);
var app = builder.Build();

app.Urls.Add("http://0.0.0.0:5000");

// ====================================================================================
//                          CONFIGURAÇÃO
// ====================================================================================

// Cérebro principal: Claude. As chaves NUNCA ficam no código.
//   dotnet user-secrets set "Anthropic:ApiKey" "<sua-chave>"   (ou variável ANTHROPIC_API_KEY)
//   dotnet user-secrets set "Anthropic:Model" "<modelo>"       (opcional; padrão: claude-haiku-5-5)
string? anthropicApiKey = builder.Configuration["Anthropic:ApiKey"] ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
string? anthropicModelo = builder.Configuration["Anthropic:Model"];
if (string.IsNullOrWhiteSpace(anthropicApiKey))
    Console.WriteLine("[EZIO] AVISO: chave do Claude não configurada; usando só o Gemini. Rode: dotnet user-secrets set \"Anthropic:ApiKey\" \"<sua-chave>\"");

// Reserva: Gemini. Ordem de leitura: user-secrets / appsettings ("Gemini:ApiKey"),
// variável de ambiente Gemini__ApiKey ou GEMINI_API_KEY.
//   dotnet user-secrets set "Gemini:ApiKey" "<sua-chave>"
string? geminiApiKey = builder.Configuration["Gemini:ApiKey"] ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY");
// O gemini-2.5-flash não está mais disponível para chaves novas. Para trocar: user-secrets "Gemini:Model".
string geminiModelo = builder.Configuration["Gemini:Model"] ?? "gemini-3.5-flash-lite";

if (string.IsNullOrWhiteSpace(geminiApiKey))
    Console.WriteLine("[EZIO] AVISO: chave do Gemini (reserva) não configurada. Rode: dotnet user-secrets set \"Gemini:ApiKey\" \"<sua-chave>\"");

// Voz neural do Azure Speech; sem chave e região, o Ezio fala com a voz do Windows.
//   dotnet user-secrets set "Azure:SpeechKey" "<chave>"        (ou AZURE_SPEECH_KEY)
//   dotnet user-secrets set "Azure:SpeechRegion" "<região>"    (ex.: brazilsouth; ou AZURE_SPEECH_REGION)
//   dotnet user-secrets set "Azure:Voz" "pt-BR-FranciscaNeural" (opcional; padrão: pt-BR-AntonioNeural)
//   dotnet user-secrets set "Azure:Velocidade" "+20%"          (opcional; padrão: +10%)
string? azureChave = builder.Configuration["Azure:SpeechKey"] ?? Environment.GetEnvironmentVariable("AZURE_SPEECH_KEY");
string? azureRegiao = builder.Configuration["Azure:SpeechRegion"] ?? Environment.GetEnvironmentVariable("AZURE_SPEECH_REGION");
if (string.IsNullOrWhiteSpace(azureChave) || string.IsNullOrWhiteSpace(azureRegiao))
    Console.WriteLine("[EZIO] AVISO: voz do Azure não configurada; usando a voz do Windows. Rode: dotnet user-secrets set \"Azure:SpeechKey\" \"<chave>\" e \"Azure:SpeechRegion\" \"<região>\"");

// Token que o relógio (ESP8266) envia no header X-Ezio-Token. Sem token configurado a API
// continua aberta (compatível com o firmware atual), mas com aviso no console.
//   dotnet user-secrets set "Ezio:ApiToken" "<um-segredo-qualquer>"
string? apiToken = builder.Configuration["Ezio:ApiToken"] ?? Environment.GetEnvironmentVariable("EZIO_API_TOKEN");
if (string.IsNullOrWhiteSpace(apiToken))
    Console.WriteLine("[EZIO] AVISO: API sem token; qualquer aparelho da rede pode usá-la. Rode: dotnet user-secrets set \"Ezio:ApiToken\" \"<segredo>\"");

string caminhoAnotacoes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "ezio_memoria.txt");

// ====================================================================================
//                          MONTAGEM
// ====================================================================================

// Um HttpClient só, reaproveitado (criar um por chamada esgota sockets com o tempo).
var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

// Barramento criado antes da voz para que as publicações dos próximos passos recebam a mesma instância.
var barramento = new BarramentoEventos(TimeProvider.System);

var rosto = new ControleRosto(barramento, TimeProvider.System);

var estado = new EstadoEzio();
var monitor = new MonitorSistema();
var ouvido = new Ouvido();
// Clima e Anotacoes são compartilhados com o coletor: o cache do clima vale para os dois.
var clima = new Clima(http, TimeProvider.System);
var anotacoes = new Anotacoes(caminhoAnotacoes);
var cerebro = new CerebroComReserva(
    new CerebroClaude(http, anthropicApiKey, anthropicModelo),
    new Gemini(http, geminiApiKey, geminiModelo));
var acoesPc = new AcoesWindows(monitor, clima, anotacoes, new Aplicativos());
var memoria = new Memoria(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ezio"));
var conversa = new SessaoConversa(cerebro, ouvido, new FalaDoEzio(), TimeProvider.System,
    new FerramentasEzio(acoesPc, memoria), memoria);
Console.WriteLine($"[EZIO] Memória: {memoria.Fatos().Count} fato(s) em {memoria.CaminhoFatos}");
var executor = new ExecutorComandos(
    cerebro,
    clima,
    anotacoes,
    monitor,
    ouvido,
    estado,
    rosto,
    conversa);

ISintetizador? vozAzure = string.IsNullOrWhiteSpace(azureChave) || string.IsNullOrWhiteSpace(azureRegiao)
    ? null
    : new SintetizadorAzure(http, azureChave, azureRegiao, builder.Configuration["Azure:Voz"], builder.Configuration["Azure:Velocidade"]);
Fala.ConfigurarVoz(new VozEzio(vozAzure, new SintetizadorWindows(), TimeProvider.System));
if (vozAzure != null) Console.WriteLine($"[EZIO] Voz: {vozAzure.Nome}.");
if (vozAzure != null)
{
    ouvido.ReconhecedorLivre = new ReconhecedorAzure(azureChave!, azureRegiao!);
    Console.WriteLine("[EZIO] Fala livre: Azure (ditado do Windows de reserva).");
}

// O microfone capta a voz do próprio Ezio: enquanto ele fala, a escuta de comandos fica pausada.
Fala.ConfigurarPausaDaEscuta(ouvido.PausarAsync, ouvido.RetomarAsync);

// Publicação da voz: rosto, comandos reconhecidos e falas seguem para quem assina /eventos.
Fala.ConfigurarEventos(
    aoComecar: (texto, tipo) =>
    {
        rosto.AoFalar();
        barramento.Publicar(new EventoFala(texto, tipo));
    },
    aoTerminar: () =>
    {
        barramento.Publicar(new EventoFalaFim());
        rosto.AoFimDaFala();
    });
ouvido.AoReconhecer = (frase, comando) =>
{
    barramento.Publicar(new EventoComando(frase, comando));
    rosto.AoComando();
};
ouvido.AoOuvir = rosto.AoOuvir;
// No modo conversa, cada frase do Alex aparece na ilha como "Você: ..." antes da resposta.
conversa.AoOuvirFrase = frase =>
{
    estado.UltimaInteracaoVoz = DateTime.Now;
    barramento.Publicar(new EventoComando(frase, "conversa"));
    rosto.AoComando();
};
conversa.AoPensar = rosto.AoPensar;
conversa.AoErro = rosto.AoErro;
ouvido.AoErro = rosto.AoErro;

// Dormir é decidido por tempo, não por evento: um timer confere o rosto a cada 30 s.
var parada = app.Lifetime.ApplicationStopping;
_ = Task.Run(async () =>
{
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
    try { while (await timer.WaitForNextTickAsync(parada)) rosto.Verificar(); }
    catch (OperationCanceledException) { }
});
_ = Task.Run(() => new ColetorPeriodico(barramento, monitor, clima, anotacoes, TimeProvider.System).RodarAsync(parada));
executor.Acoes = acoesPc;
_ = ouvido.IniciarAsync(executor.ExecutarAsync);

app.UseWebSockets();
app.MapRelogioApi(apiToken, monitor, estado);
app.MapEventos(apiToken, barramento);

app.Run();

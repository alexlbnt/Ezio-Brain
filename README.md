# 🦅 Ezio Project

O Ezio é um assistente pessoal inteligente que integra software desktop e hardware IoT para criar uma experiência imersiva de controle e monitoramento.

## 🚀 Funcionalidades

### 🖥️ Desktop (C#)
- **IA Generativa:** Usa o Claude (Anthropic, modelo Haiku) para respostas inteligentes e sarcásticas, com o Google Gemini de reserva.
- **Comandos de Voz:** Reconhecimento de fala do Windows (offline, pt-BR) para mídia, abertura de apps e automação.
- **Chamar pelo nome:** diga "Ezio, ..." com o pedido na mesma frase (ex.: "Ezio, que horas são?"), ou só "Ezio" e espere o bipe. Ele responde e continua ouvindo por 8 s, para você emendar outra pergunta sem repetir o nome. O Windows reconhece o "Ezio" offline; o pedido, gravado na memória por poucos segundos, é transcrito pelo Azure Speech. Se o Windows ouvir só o nome, o Ezio bipa na hora; se ouvir o nome com mais alguma coisa e ficar em dúvida, o trecho vai ao Azure para conferir se era com ele (no máximo 10 vezes por minuto).
- **Modo conversa:** diga "Ezio, vamos conversar" e fale livremente, como numa ligação. O Ezio lembra do que foi dito e responde frase a frase. Para sair, diga "tchau Ezio" (ou fique 20 s em silêncio). Usa o mesmo ditado das anotações, então exige o reconhecimento de fala online.
  Durante a conversa ele também age no PC quando você pede: música (tocar, pausar, próxima, anterior; logo depois de abrir o Spotify, o "tocar" espera ele carregar), volume, abrir qualquer aplicativo do menu Iniciar pelo nome (Spotify, Chrome, Discord...; se o nome for ambíguo, ele pergunta qual), anotar e ler anotações, clima, status do PC, música atual, ler o texto copiado e bloquear a tela (só depois de confirmar). A lista de ações é fechada: ele nunca roda comandos livres no sistema. Com o Gemini de reserva, ele só conversa.
  Ele também tem memória permanente: diga "lembra que..." ou "esquece que..." na conversa. Os fatos ficam em `%LOCALAPPDATA%\Ezio\memoria.md` (uma linha "- " por fato; pode editar à mão) e entram em toda conversa nova, junto com um resumo da conversa anterior (`ultima-conversa.txt`).
- **Agenda e tarefas (Google):** "o que tenho amanhã?", "marca dentista terça às três", "passa a reunião para as dez", "já paguei o boleto, pode riscar". Ele lê o que entendeu e só altera depois do seu "sim". Para conectar a conta, veja [docs/google.md](docs/google.md).
- **Iniciativa:** com a conta Google conectada, ele resume o dia na primeira conversa, avisa antes de cada compromisso (10 minutos, ou o lembrete que você pediu), lembra às 17h as tarefas que vencem no dia e às vezes sugere algo. Não fala por conta própria das 22h às 7h (ajuste em `Silencio:Inicio` e `Silencio:Fim`) nem enquanto outro programa usa o microfone.
- **Anotações por voz:** Ditado salvo em `ezio_memoria.txt` na Área de Trabalho.
- **Leitura Inteligente:** Lê e resume textos copiados para a área de transferência.
- **Host Local:** Serve uma API HTTP para comunicar com o hardware externo.

### ⌚ Hardware (ESP8266)
- **Display OLED:** Mostra emoções (normal, bravo, dormindo), relógio digital e dados do Spotify.
- **Controle Remoto:** Botões físicos para passar músicas e alterar modos de visualização.
- **Feedback Visual:** LED RGB que reage ao status do sistema e à voz.
- **Autonomia:** Sincronização de hora via Internet (NTP) e atualizações de código via Wi-Fi (OTA).

> O código do firmware do ESP8266 não está neste repositório.

## ⚙️ Configuração

Requisitos: Windows 10/11 e .NET 10 SDK.

```powershell
# Chave do Claude (cérebro principal), criada no Console da Anthropic (platform.claude.com)
dotnet user-secrets set "Anthropic:ApiKey" "<sua-chave>"

# Opcional: outro modelo do Claude (padrão: claude-haiku-5-5)
dotnet user-secrets set "Anthropic:Model" "<modelo>"

# Voz neural do Azure Speech (recomendado). Sem ela, o Ezio fala com a voz do Windows.
dotnet user-secrets set "Azure:SpeechKey" "<chave>"
dotnet user-secrets set "Azure:SpeechRegion" "<região>"      # ex.: brazilsouth

# Opcional: outra voz pt-BR e outra velocidade (padrão: pt-BR-AntonioNeural, +10%)
dotnet user-secrets set "Azure:Voz" "pt-BR-FranciscaNeural"
dotnet user-secrets set "Azure:Velocidade" "+20%"

# Chave do Gemini (reserva: usado quando o Claude não está configurado ou falha)
dotnet user-secrets set "Gemini:ApiKey" "<sua-chave>"

# Opcional: outro modelo (padrão: gemini-3.5-flash-lite)
dotnet user-secrets set "Gemini:Model" "<modelo>"

# Recomendado: token da API do relógio
dotnet user-secrets set "Ezio:ApiToken" "<um-segredo>"
```

Os comandos `dotnet user-secrets` rodam dentro de `src/EzioHost` (a ilha usa o mesmo `UserSecretsId` e lê o mesmo token).
No dia a dia, quem sobe o Ezio é a ilha (veja abaixo). Para desenvolver o núcleo com o console à vista:

```powershell
dotnet run --project src/EzioHost
```

Também valem as variáveis de ambiente `ANTHROPIC_API_KEY`, `AZURE_SPEECH_KEY`, `AZURE_SPEECH_REGION`, `GEMINI_API_KEY` e `EZIO_API_TOKEN`.
Se o Azure falhar (sem internet, chave errada, limite), o Ezio fala com a voz do Windows e tenta o Azure de novo após 2 minutos.
Sem nenhuma das chaves de IA, os comandos rápidos (música, volume, apps) continuam funcionando; só as respostas faladas ficam indisponíveis.
Para o ditado das anotações, ligue **Reconhecimento de fala online** em Configurações > Privacidade e segurança > Fala.
Para ver o que o reconhecedor capta, rode com `EZIO_DEBUG_VOZ=1`.

## 🏝️ Ilha

A ilha é a janela flutuante no topo da tela (os olhos do Ezio e os cartões). Ela também cuida do núcleo.

Os olhos são animados quadro a quadro:
- **Emoções:** na conversa, o Claude abre cada resposta com uma etiqueta de emoção ("[feliz]", "[animado]", "[surpreso]", "[confuso]", "[triste]" ou "[neutro]"). A etiqueta não é falada; ela muda o rosto enquanto ele fala e por mais 3 s depois.
- **Vida própria:** piscadas (às vezes duplas), olhadas para os lados, o olhar segue o mouse quando ele chega perto, os olhos balançam quando há música tocando, pulsam com a voz enquanto ele ouve e "respiram" quando ele dorme.
- **Microfone mudo:** o botão de microfone no canto do painel (passe o mouse na ilha para abri-lo) faz o Ezio parar de ouvir de vez: comandos, "Ezio, ...", conversa e a gravação do pedido. Mudo, um microfone vermelho riscado fica ao lado dos olhos. Clique de novo para ele voltar a ouvir. Ao reiniciar, ele volta ouvindo. O botão chama `POST /api/microfone/mudo` e `POST /api/microfone/ligado` no núcleo.
- **Sons:** tons curtos e baixos, gerados na hora, ao conectar, acordar, dormir, pensar, dar erro e em cada emoção. Desligue em **Sons da ilha**, na bandeja (fica gravado em `HKCU\Software\Ezio`).

**Publicar e rodar:**

```powershell
.\publicar.ps1
.\publish\Ezio.Ilha.exe
```

O `publicar.ps1` publica o núcleo e a ilha juntos na pasta `publish\` (ignorada pelo git), usando o .NET 10 já instalado.
Ao abrir, a ilha verifica se o núcleo está no ar; se não estiver, inicia o `EzioHost.exe` da mesma pasta, sem janela.
Se esse núcleo cair, ela o reinicia (no máximo 3 vezes por minuto; depois desiste e os olhos ficam cinza).
Um núcleo aberto por `dotnet run` é usado como está e nunca é derrubado pela ilha.
Só roda uma ilha por vez: abrir de novo não faz nada.

**Bandeja** (ícone ao lado do relógio do Windows, botão direito):
- **Mostrar/esconder a ilha**: a voz continua funcionando com ela escondida. Ao abrir, ela sempre aparece.
- **Microfone mudo**: o mesmo que o botão de microfone da ilha.
- **Sons da ilha**: liga/desliga os sons que acompanham o rosto.
- **Abrir ao iniciar o Windows**: liga/desliga o valor `EzioIlha` em `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, apontando para o `Ezio.Ilha.exe` em uso.
- **Sair**: fecha a ilha e o núcleo que ela iniciou.

Com um app em tela cheia (vídeo em F11, jogo, apresentação) a ilha some sozinha e volta ao sair.

**Logs:** `%LOCALAPPDATA%\Ezio\logs\`, um arquivo por dia: `nucleo-AAAA-MM-DD.log` (o que o núcleo iniciado pela ilha escreveria no console) e `ilha-AAAA-MM-DD.log` (início e quedas do núcleo, erros da ilha).

## 🔌 API (porta 5000)

| Método | Rota             | Descrição                                   |
|--------|------------------|---------------------------------------------|
| GET    | `/api/status`    | CPU, RAM livre, hora, interação e música    |
| POST   | `/api/next`      | Próxima música                              |
| POST   | `/api/anterior`  | Música anterior                             |
| POST   | `/api/playpause` | Tocar / pausar                              |
| WS     | `/eventos`       | Canal de eventos em tempo real (JSON)       |

Com `Ezio:ApiToken` configurado, toda chamada precisa do header `X-Ezio-Token: <segredo>`; sem ele, a resposta é `401`.
Sem token configurado a API fica aberta para a rede local (um aviso aparece no console ou no log do núcleo).

O `/eventos` segue a mesma regra do token (`X-Ezio-Token` quando configurado); sem token, só aceita conexões de loopback. Requisições com header `Origin` (navegadores) são recusadas.

## 🗂️ Estrutura do projeto

```
Ezio-Brain/
├── EzioHost.sln
├── publicar.ps1                    # Publica núcleo e ilha em publish/
├── src/
│   ├── Ezio.Contratos/             # Eventos trocados entre o núcleo e a ilha
│   ├── Ezio.Ilha/                  # Janela flutuante (WPF), bandeja e ciclo de vida do núcleo
│   └── EzioHost/
│       ├── Program.cs              # Lê a configuração e monta as peças
│       ├── EstadoEzio.cs           # Última interação por voz (lida pelo /api/status)
│       ├── Api/
│       │   └── RelogioApi.cs       # Endpoints do relógio e filtro do token
│       ├── Servicos/
│       │   ├── Cerebro.cs          # ICerebro e a troca para a reserva quando o principal falha
│       │   ├── CerebroClaude.cs    # Claude (cérebro principal)
│       │   ├── Gemini.cs           # Gemini (reserva)
│       │   ├── Ferramentas.cs      # Ações que o Claude pode pedir na conversa (lista fechada, entrada validada)
│       │   ├── Memoria.cs          # Memória permanente (memoria.md) e resumo da última conversa
│       │   ├── Clima.cs            # Temperatura de Goiânia (Open-Meteo)
│       │   └── Anotacoes.cs        # Arquivo de anotações (ezio_memoria.txt)
│       ├── Sistema/
│       │   ├── WindowsNativo.cs    # Bloqueio de tela e teclas de mídia/volume
│       │   ├── MonitorSistema.cs   # CPU e RAM
│       │   ├── Spotify.cs          # Música atual pelo título da janela
│       │   ├── AcoesWindows.cs     # Executa no Windows as ações pedidas na conversa
│       │   ├── Aplicativos.cs      # Acha e abre os aplicativos do menu Iniciar pelo nome
│       │   └── AreaTransferencia.cs # Texto copiado
│       └── Voz/
│           ├── FrasesVoz.cs        # Frases aceitas → comando interno
│           ├── Ouvido.cs           # Escuta contínua, vigia de travamento e ditado
│           ├── SessaoConversa.cs   # Modo conversa: ciclo ouvir → pensar → falar e despedida
│           ├── SeparadorFrases.cs  # Divide a resposta em streaming em frases para falar logo
│           ├── ExecutorComandos.cs # O que cada comando faz
│           ├── Fala.cs             # Fala do Ezio: pausa a escuta, avisa a ilha e toca o áudio
│           ├── VozEzio.cs          # Azure com a voz do Windows de reserva; prepara a próxima frase
│           └── Sintetizadores.cs   # Azure Speech, voz do Windows (SAPI) e reprodução do WAV
└── tests/
    └── EzioHost.Testes/            # Testes xUnit (dotnet test)
```

**Para adicionar um comando de voz:** inclua a frase em `src/EzioHost/Voz/FrasesVoz.cs` e trate o comando interno no `switch` de `src/EzioHost/Voz/ExecutorComandos.cs`.

## 🛠️ Tecnologias Utilizadas

- **Linguagens:** C#, C++ (Arduino)
- **Hardware:** ESP8266, SH1106 OLED, NeoPixel
- **APIs:** Claude (Anthropic), Azure AI Speech, Google Gemini AI, Open-Meteo, Windows Speech (WinRT), Windows Native APIs

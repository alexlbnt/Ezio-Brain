# Ilha do Ezio — design

Data: 2026-12-11 · Status: aguardando aprovação

## Intenção

O Ezio hoje é um programa de console. Ele escuta comandos de voz, responde com o Gemini e serve uma API para o relógio (ESP8266). Ele não tem cara no PC: o único jeito de ver o que está acontecendo é o console ou o relógio.

O Ezio ganha uma **ilha**: uma janela pequena e flutuante no topo da tela, inspirada no Bugio (https://macaquinho.pages.dev/bugio). A ilha tem dois papéis:

1. **Rosto da voz**: mostrar que o Ezio está ouvindo, pensando ou falando, e o que ele respondeu.
2. **Painel de informações**: deixar ver de relance o que o Ezio já sabe (hora, clima, música, CPU/RAM, última conversa, anotações).

Junto com a ilha vem a **escalabilidade**: o "cérebro" (voz, IA, API) é separado da "cara" (ilha). A ilha vira só mais um cliente do cérebro, como o relógio. Uma interface futura (celular, outra tela, nova versão do relógio) se conecta ao mesmo canal sem mexer no núcleo.

## Metas

- Ilha sempre visível no topo da tela, com os olhos de pixel do relógio.
- Rosto que reage à voz em tempo real: dormindo, normal, ouvindo, pensando, falando, bravo.
- Painel com um cartão por vez: Início, Música, Meu PC, Conversa, Anotações.
- Núcleo separado da ilha, com um canal de eventos em tempo real que qualquer cliente pode usar.
- Uso no dia a dia sem console: ícone na bandeja e opção de abrir com o Windows.

## Fora do escopo (por enquanto)

- Informações novas que o Ezio ainda não coleta (agenda, água, foco, agentes de IA etc.). O painel mostra só o que já existe.
- Mudar a ilha de posição (o Bugio tem 8 posições). Fica fixa no centro do topo.
- Digitar comandos na ilha, ditado por tecla, atalhos globais.
- Mudar o firmware ou o protocolo do relógio. A API atual (`/api/status`, `/api/next`, `/api/playpause`) continua idêntica.
- Instalador, atualização automática, Mac.

## O que seria um fracasso mesmo funcionando

- A ilha atrapalhar: roubar o foco do teclado, aparecer no Alt+Tab ou na barra de tarefas, ficar por cima de jogos e vídeos em tela cheia, ou bloquear cliques fora dela.
- A voz piorar ou cair por causa da ilha. A escuta contínua, o vigia de travamento e a pausa durante a fala têm de continuar como estão.
- O relógio parar de funcionar ou mudar de comportamento.
- A ilha pesar no PC: ela fica aberta o dia todo.

## Restrições

- Windows 10/11, .NET 10 (o projeto acabou de migrar para .NET 10).
- O núcleo continua sendo `Microsoft.NET.Sdk.Web` na porta 5000, acessível pela rede local (o relógio depende disso).
- Mesma segurança da API atual: com `Ezio:ApiToken` configurado, toda conexão precisa do token.
- Código, nomes e textos em português, seguindo o estilo do repositório (`Voz/`, `Sistema/`, `Servicos/`, comentários explicando o porquê).

## Abordagens consideradas

1. **Ilha no mesmo processo.** Uma janela WPF dentro do host atual, com os eventos indo direto pela memória. É a mais rápida de fazer, mas cérebro e cara ficam colados: um travamento da ilha derruba a voz, e toda interface nova teria de ser costurada lá dentro. Descartada porque vai contra a escalabilidade.
2. **Núcleo e ilha separados, conversando por eventos (escolhida).** O núcleo publica eventos por WebSocket. A ilha é um app WPF à parte que se conecta a esse canal. Dá mais trabalho no início (dois processos, protocolo, reconexão), mas a ilha vira um cliente qualquer e uma falha de um lado não derruba o outro.
3. **Separados, com a ilha em HTML (WebView2).** A mesma arquitetura da 2, mas a ilha desenhada em HTML/CSS. As animações seriam mais fáceis, mas o custo é cerca de 100 MB a mais de memória para algo que fica aberto o dia inteiro, e a casca C# continuaria necessária. Descartada pelo peso.

O WinUI 3 foi descartado para a ilha porque janela transparente e sem borda dá muito trabalho nele. O WPF faz isso com facilidade.

**Alexandre escolheu a abordagem 2.**

## Decidido com o Alexandre

- **Rosto:** os mesmos olhos de pixel do OLED do relógio (azuis, quadradinhos, com brilho), com as emoções do relógio. Tela e relógio contam a mesma história. Modelo de referência: opção A em `.superpowers/brainstorm/*/content/rosto-da-ilha.html`.
- **Painel:** um cartão por vez, como no Bugio. Troca com a roda do mouse ou clicando nos pontinhos. Modelo de referência: opção B em `.../painel-aberto.html`.
- **Conteúdo:** só o que o Ezio já sabe.
- **Arquitetura:** abordagem 2.

## Propostas aceitas (decisões do Claude que o Alexandre confirmou)

- **Posição:** centro do topo do monitor principal, sempre por cima das outras janelas.
- **Abrir e fechar:** abre ao passar o mouse e fecha quando o mouse sai.
- **Resposta por voz:** quando o Ezio fala, a ilha abre sozinha no cartão Conversa por cerca de 6 segundos e depois volta aos olhos. Se o mouse estiver em cima, ela não fecha.
- **Tela cheia:** a ilha some em jogos e vídeos em tela cheia e volta quando você sai.
- **Bandeja:** ícone perto do relógio do Windows com as opções Abrir/fechar a ilha, Abrir ao iniciar o Windows e Sair. Nenhuma janela de console.
- **Estados do rosto:** dormindo, normal, ouvindo, pensando, falando e bravo (detalhes abaixo).

## Arquitetura

```
┌──────────────── Núcleo (EzioHost, sem janela) ────────────────┐
│ Ouvido ─┐                                                      │
│ Fala ───┼──► BarramentoEventos ──► /eventos (WebSocket) ───────┼──► Ilha (WPF)
│ Executor┘        ▲                                             │       │
│ Coletor periódico (CPU/RAM/música/clima/anotações) ─┘          │       │
│                                                                │       │
│ /api/status, /api/next, /api/playpause (relógio, inalterados) ◄┼── Relógio
│ /api/anterior (novo)                                          ◄┼── Ilha (botões de música)
└────────────────────────────────────────────────────────────────┘
```

### Estrutura da solution

Hoje o `EzioHost.csproj` está na raiz, e o SDK compila todo `*.cs` abaixo dela. Por isso um projeto novo dentro dessa pasta seria compilado junto. A solution passa a ser:

```
Ezio-Brain/
├── EzioHost.sln
├── src/
│   ├── EzioHost/          # o núcleo atual, movido para cá (Voz/, Sistema/, Servicos/, Api/)
│   ├── Ezio.Contratos/    # tipos das mensagens do canal de eventos (biblioteca, sem dependências)
│   └── Ezio.Ilha/         # app WPF: janela da ilha + bandeja + inicialização do núcleo
└── tests/                 # ver "Testes"
```

Mover os arquivos com `git mv` preserva o histórico. O README é atualizado com a nova estrutura e com o jeito de rodar.

### Núcleo: canal de eventos

- **`BarramentoEventos`** (novo, no núcleo): recebe eventos de qualquer parte do núcleo e os repassa a todos os clientes conectados. Guarda o **último estado completo** para enviar a um cliente que acabou de se conectar.
- **`/eventos`**: endpoint WebSocket na porta 5000. Mensagens em JSON, uma por quadro, sempre com um campo `tipo`.
- **Segurança do `/eventos`** *(decisão do Claude)*: o canal transmite as frases ditas, as respostas e as anotações, então é mais protegido que a API do relógio.
  - Com `Ezio:ApiToken` configurado: exige `X-Ezio-Token`, com a mesma comparação em tempo constante.
  - Sem token: aceita só conexões de localhost (loopback). Pela rede, recusa.
  - Nos dois casos, recusa pedidos que trazem o header `Origin`, para que nenhum site aberto no navegador consiga se conectar ao `ws://localhost:5000`. Clientes nativos (a ilha) não mandam `Origin`. Um futuro cliente web vai precisar de outra forma de autenticação (token por query ou subprotocolo), que fica para quando ele existir.
- Ao conectar, o cliente recebe primeiro um **`estado`** com tudo (rosto, telemetria, música, clima, última conversa, anotações). Depois recebe só eventos de mudança.
- Um cliente lento ou caído não pode atrasar a voz: a publicação nunca espera um cliente. Se um cliente não acompanhar, ele é desconectado e se reconecta depois.

**Eventos** (os tipos ficam em `Ezio.Contratos`, e os nomes finais são escolha de quem construir):

| Evento | Quando | Dados |
|---|---|---|
| `estado` | logo ao conectar | tudo abaixo |
| `rosto` | o humor muda | `dormindo` / `normal` / `ouvindo` / `pensando` / `falando` / `bravo` |
| `comando` | o Ouvido aceita uma frase | frase ouvida (ex.: "ezio clima"), comando interno |
| `fala` | o Ezio começa a falar | texto falado |
| `fala_fim` | a fala termina | — |
| `telemetria` | a cada ~2 s | CPU %, RAM livre (MB) |
| `musica` | quando a música muda | artista, título, tocando/pausado |
| `clima` | a cada ~15 min | temperatura de Goiânia |
| `anotacoes` | o arquivo muda | as últimas ~5 linhas |

### Núcleo: de onde vêm os eventos

- **`Ouvido`**: publica `comando` com a frase reconhecida (`resultado.Text`), que hoje só vai para o console. Publica `rosto=ouvindo` enquanto o reconhecedor detecta fala (`SpeechDetected`) e durante o ditado.
- **`ExecutorComandos`**: publica `rosto=pensando` enquanto espera o Gemini ou o clima, e `rosto=bravo` quando o comando falha (Gemini sem chave ou com erro, ditado recusado). *(Decisão do Claude: na conversa foi proposto "bravo" também para respostas sarcásticas, mas o núcleo não tem como saber se uma resposta do Gemini é sarcástica. Por isso fica só nos erros.)*
- **`Fala`**: publica `fala` com o texto e `rosto=falando` antes de sintetizar, e `fala_fim` depois. Usa um gancho no mesmo estilo do `ConfigurarPausaDaEscuta` que já existe.
- **Coletor periódico** (novo): lê CPU/RAM (`MonitorSistema`), música (`Spotify`) e clima (`Clima`), e vigia o `ezio_memoria.txt`. Só publica quando o valor muda (a telemetria sai sempre). O clima passa a ter cache de 15 minutos, e o comando "clima" usa esse mesmo cache.
- **Dormindo/normal**: sem interação por voz há 5 minutos, o rosto vai para `dormindo`. Qualquer comando acorda.

### Núcleo: o que não muda

- `/api/status`, `/api/next` e `/api/playpause` continuam com as mesmas rotas, os mesmos campos e o mesmo token.
- A lógica de escuta, pausa e vigia do `Ouvido` fica igual. Só ganha as chamadas de publicação.
- Continua dando para rodar o núcleo sozinho com `dotnet run` (útil no desenvolvimento), com o console mostrando os logs como hoje.

### Núcleo: novidade pequena na API

- `POST /api/anterior` (música anterior, tecla `VK_MEDIA_PREV_TRACK`) para o botão ⏮ da ilha. Usa o mesmo filtro de token.

### Ilha: janela

- WPF, sem borda, fundo transparente, sempre por cima.
- **Não rouba o foco nem aparece no Alt+Tab ou na barra de tarefas** (`WS_EX_NOACTIVATE`, `WS_EX_TOOLWINDOW`). A área transparente em volta não bloqueia cliques.
- Fechada: pílula preta (cerca de 140×36 px) com os dois olhos. Em `falando`, a pílula se alarga e mostra a frase passando ao lado dos olhos.
- Aberta: pílula maior (cerca de 260 px de largura) com o cabeçalho (olhos + nome do cartão), o cartão atual e os pontinhos embaixo. A transição entre fechada e aberta é animada (expandir/encolher).
- Respeita o DPI do monitor.
- **Tela cheia:** a cada ~1 s verifica se a janela em primeiro plano ocupa o monitor inteiro (e não é a área de trabalho). Se ocupar, esconde a ilha.

### Ilha: olhos

- Reproduzem o rosto do OLED: blocos azuis (`#7dd3fc` como referência) com brilho e bordas retas.
- Por estado:
  - `dormindo`: olhos como tracinhos finos.
  - `normal`: olhos abertos, piscando de vez em quando.
  - `ouvindo`: olhos maiores, com "ouvindo…" ao lado.
  - `pensando`: olhos olhando para cima ou para os lados, alternando.
  - `falando`: olhos normais, com o texto ao lado.
  - `bravo`: olhos inclinados, como o "bravo" do relógio.
- O firmware não está neste repositório, então o formato exato dos olhos do relógio não está disponível. O construtor reproduz pelo estilo (a opção A do modelo) e o Alexandre ajusta olhando.
- **Desconectado** (núcleo fora do ar): olhos apagados (cinza). A ilha tenta reconectar a cada 3 s.

### Ilha: cartões

| Cartão | Conteúdo | Ações |
|---|---|---|
| Início | hora (atualizada localmente), temperatura de Goiânia | — |
| Música | artista e título do Spotify, ou "Pausado"/"Nenhuma música" | ⏮ ⏯ ⏭ (chamam a API do núcleo) |
| Meu PC | CPU % e RAM livre, com barrinhas | — |
| Conversa | a frase que você disse, a resposta do Ezio e há quanto tempo | — |
| Anotações | as últimas linhas do `ezio_memoria.txt` | — |

- O cartão inicial ao abrir pelo mouse é o último visto. Ao abrir sozinha por causa de uma fala, vai para Conversa.
- Roda do mouse ou clique nos pontinhos troca de cartão.

### Ilha: abertura sozinha na fala *(decisão do Claude)*

- **Respostas de verdade** abrem a ilha no cartão Conversa. São as falas que vêm do Gemini (acordar, clima, status, ler isso, ler anotações, quem é você) e as mensagens de erro. A ilha fica aberta **durante toda a fala e mais 6 s depois do `fala_fim`**. Se o mouse estiver em cima, não fecha.
- **Confirmações curtas** ("Chrome.", "Anotado.", "Limpo.", "Pode ditar.", "Iniciando bloqueio.") não abrem o painel. Só aparecem passando na pílula, ao lado dos olhos, enquanto são faladas.
- Para isso, o evento `fala` leva um campo que diz se é resposta ou confirmação. Quem fala sabe qual é: o `ExecutorComandos` e o `Ouvido` marcam na chamada.
- **Conversa** = o último `comando` seguido das falas de resposta a ele. Uma fala de resposta sem `comando` antes (por exemplo, um erro do ditado) aparece só com o texto do Ezio, sem a linha "você disse".

### Ilha: bandeja e ciclo de vida

- Ícone na bandeja com: **Mostrar/esconder a ilha**, **Abrir ao iniciar o Windows** (marca/desmarca a chave `HKCU\...\Run` da ilha) e **Sair**.
- **Mostrar/esconder** *(decisão do Claude)* esconde a janela inteira, como o "Chamar/esconder" do Bugio. Escondida, ela não aparece nem quando o Ezio fala; a voz continua funcionando normalmente. A escolha não é guardada: ao iniciar, a ilha sempre aparece. Esconder pela bandeja e esconder por tela cheia são independentes: a ilha só aparece quando nenhum dos dois a esconde.
- Ao abrir, a ilha verifica se o núcleo está no ar (conectando em `/eventos`). Se não estiver, inicia o executável do núcleo sem janela e guarda o processo.
- **Sair** encerra a ilha e também o núcleo, **mas só se foi ela que o iniciou**. Um núcleo rodando por `dotnet run` no desenvolvimento não é derrubado.
- Se o núcleo iniciado pela ilha cair, ela o reinicia (no máximo 3 vezes em 1 minuto; depois desiste e mostra os olhos apagados).
- Os logs do núcleo iniciado pela ilha, que hoje vão para o console, passam a ir para um arquivo de log (local e rotação ficam com o construtor).
- **Como roda no dia a dia** *(decisão do Claude)*: um script `publicar.ps1` na raiz roda `dotnet publish` dos dois executáveis para **uma única pasta** (`publish/`, ignorada pelo git), framework-dependent (usa o .NET 10 já instalado). A ilha procura o `EzioHost.exe` na própria pasta. A chave `Run` aponta para a `Ezio.Ilha.exe` dessa pasta. O núcleo continua `Exe` (assim o `dotnet run` mostra o console no desenvolvimento) e a ilha o inicia com `CreateNoWindow`. O núcleo define a raiz de conteúdo como a pasta do próprio executável (`AppContext.BaseDirectory`), para achar o `appsettings.json` seja quem for que o inicie.
- **Token:** a ilha usa o mesmo `UserSecretsId` do núcleo para ler o mesmo `Ezio:ApiToken`, ou a variável `EZIO_API_TOKEN`. A ilha se conecta sempre em `localhost:5000`.

## Testes

O repositório não tem testes hoje. Proposta:

- Projeto de testes (xUnit) para o que é lógica pura: o `BarramentoEventos` (estado completo ao conectar, cliente lento não trava a publicação), as transições de rosto (dormindo após 5 min, bravo em erro), o parser da música do Spotify e a serialização dos eventos em `Ezio.Contratos`.
- Teste de integração do `/eventos` com `WebApplicationFactory`: com token configurado, conexão sem token é recusada; o primeiro quadro é `estado`.
- A ilha (janela, olhos, tela cheia, bandeja) é verificada à mão, com um roteiro curto no PR.

## Ponto de partida no git

O Alexandre mescla antes o PR do branch `feat/pausa-escuta-ao-falar` (pausa da escuta enquanto o Ezio fala) no `main`. Todo o trabalho da ilha parte do `main` atualizado, num branch próprio. Nada da mudança para `src/` começa antes disso.

## Fica com o construtor

- Nomes finais de classes e eventos e o formato exato do JSON, dentro do que está acima.
- Biblioteca do ícone da bandeja (`NotifyIcon` do WinForms dentro do WPF, ou outra) e como desenhar os olhos (Rectangles, Path, bitmap).
- Detalhes das animações e tempos finos (piscar, transição).
- Local e formato do arquivo de log do núcleo.
- Ordem das etapas de entrega. Sugestão: (1) mover para `src/` sem mudar comportamento; (2) barramento + `/eventos` + publicações no núcleo; (3) ilha conectando e mostrando os olhos; (4) cartões; (5) bandeja, início automático e tela cheia.

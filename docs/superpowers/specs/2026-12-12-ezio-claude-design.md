# Ezio com o Claude: conversa de verdade por voz

> Status: **aprovado em 2026-12-12.** Decisões (respostas à seção 8):
> 1. Modelo: **Claude Haiku 5.5** (`claude-haiku-5-5`).
> 2. Ligação: **opção A** (conversa contínua no PC). A opção B (telefone) sai do plano.
> 3. Voz mais natural é **prioridade**: a fase 5 sobe para logo depois da fase 2.
> 4. Gemini fica como **reserva**.
> 5. Conta no Console da Anthropic criada.
>
> Ordem das fases: 1 → 2 → 5 → 3 → 4.
>
> Progresso: fase 1 concluída (Claude como cérebro, Gemini de reserva). Fase 2 concluída (modo conversa); falta validar com voz real. Fase 5 concluída com Azure Speech (voz neural, Windows de reserva, próxima frase preparada durante a fala), validada com a chave real. Reconhecimento de fala melhor (Whisper etc.) fica para depois. Fase 3 concluída (ferramentas na conversa; bloquear a tela pede confirmação). Fase 4 concluída (memoria.md com lembrar/esquecer e resumo da conversa anterior). Falta validar as fases 2, 3 e 4 com voz real.

## 1. Por que o Ezio parece limitado hoje

O Gemini é só uma parte do problema. A limitação vem principalmente da arquitetura:

| Limitação | Onde está | Efeito |
|---|---|---|
| **Frases fechadas** | `Voz/FrasesVoz.cs`: o reconhecedor só aceita ~30 frases exatas | Não dá para perguntar nada livre. O Ezio só "conversa" quando você diz uma frase da lista. |
| **Pergunta única, sem memória** | `Servicos/Gemini.cs`: cada chamada manda um prompt isolado | Ele não lembra do que acabou de dizer, então não existe diálogo. |
| **Prompt mínimo** | Uma linha de personalidade | Pouca identidade, nenhum conhecimento sobre você. |
| **Modelo "lite"** | `gemini-3.5-flash-lite` | Respostas rasas. |
| **Não age por conta própria** | O Gemini só devolve texto | Ele não decide, por exemplo, "vou pausar a música e anotar isso". |

Trocar o Gemini pelo Claude **sem mudar isso** melhoraria a qualidade das respostas, mas o Ezio continuaria preso às frases da lista. O ganho real está em três mudanças juntas: **fala livre + memória da conversa + ferramentas**.

## 2. É viável? Sim

- O Claude é acessado pela **API da Anthropic**, e existe SDK oficial para C# (`dotnet add package Anthropic`), que é a linguagem do EzioHost.
- O projeto já tem quase tudo o que um "modo conversa" precisa: ditado livre (`Ouvido.DitarAsync`), pausa do microfone enquanto o Ezio fala, síntese de voz, rosto/olhos reagindo e o `CartaoConversa` na ilha.
- **Importante:** quem responde é o Claude pela API, não "esta conversa aqui do Claude Code". A assinatura do claude.ai/Claude Code **não inclui** a API. É preciso uma conta no Console da Anthropic (platform.claude.com), cobrada por uso (custos na seção 6).
  - Existe a alternativa de chamar o `claude -p` (Claude Code sem interface) usando a assinatura, mas cada chamada abre um processo novo e leva vários segundos. Isso é lento demais para voz. **Não recomendo.**

## 3. Como vai funcionar (visão do usuário)

```
Você:  "Ezio, vamos conversar"            ← frase fixa (continua offline)
Ezio:  "Fala, Alex. O que manda?"          ← olhos ficam em modo conversa; a ilha mostra o cartão
Você:  "Tô cansado, coloca uma música e me lembra de pagar o boleto amanhã"
Ezio:  (pausa/toca a música, salva a anotação) "Feito. Música rolando e boleto anotado pra amanhã."
Você:  "Qual a previsão pra hoje à noite?"
Ezio:  "Vinte e dois graus em Goiânia, céu limpo..."
Você:  "Valeu, tchau Ezio"                 ← ou 20 s de silêncio: volta ao modo comando
```

Durante o modo conversa, o Ezio fica num ciclo **ouvir → pensar → falar → ouvir**, parecido com uma ligação. Os comandos rápidos de hoje (volume, próxima música etc.) continuam funcionando fora dele, offline e instantâneos.

## 4. Arquitetura proposta

```
Microfone ─► Ouvido (modo comando: frases fixas, offline)
                │ "ezio vamos conversar"
                ▼
           SessaoConversa  ◄──────────────────────────────┐
             │ fala livre (ditado)                       │
             ▼                                           │
           CerebroClaude ── API Anthropic (streaming) ───┤
             │  histórico da sessão + memória persistente │
             │  ferramentas (tool use) ─► ExecutorComandos│
             ▼                                           │
           Fala (frase a frase, enquanto o resto chega) ─┘
             │
             └─► eventos ─► Ilha (olhos + CartaoConversa)
```

### Peças novas

1. **`ICerebro` + `CerebroClaude`** (`Servicos/`): uma interface única para o "cérebro". `CerebroClaude` usa o SDK oficial; o `Gemini` atual vira outra implementação dela e fica como reserva se a API do Claude falhar.
2. **`SessaoConversa`** (`Voz/`): controla o ciclo da conversa, o histórico de mensagens, o fim por frase ("tchau Ezio", "pode parar") ou por silêncio, e o limite de duração.
3. **Ferramentas (tool use)**: o Claude recebe uma lista fechada de ações que o Ezio pode executar e escolhe quando usá-las:
   - `tocar_pausar`, `proxima_musica`, `volume(+/-)`, `mudo`
   - `abrir_app(chrome|spotify|vscode|calculadora)` (lista fixa, nunca um comando livre)
   - `anotar(texto)`, `ler_anotacoes`
   - `clima`, `status_pc` (CPU/RAM), `musica_atual`
   - `ler_area_transferencia`
   - `bloquear_tela` (pede confirmação falada antes)
   - **Segurança:** nada de shell ou arquivos arbitrários. O Claude só aciona o que estiver nessa lista.
4. **Memória persistente** (`%LOCALAPPDATA%\Ezio\memoria.md`): fatos sobre você (nome, rotina, preferências, projetos) que entram no prompt de sistema. Uma ferramenta `lembrar(fato)` permite ao Ezio guardar algo quando você pede ("Ezio, lembra que minha reunião de segunda é às 9"). O arquivo é legível e editável à mão.
5. **Fala em streaming**: a resposta chega em pedaços; assim que uma frase fecha (`.`, `?`, `!`), ela já é falada. Isso reduz bastante a espera percebida.

### Personalidade

Um prompt de sistema de verdade, fixo, para aproveitar o cache de prompt da API: quem é o Ezio (estilo JARVIS, levemente sarcástico), regras de fala (frases curtas, sem markdown, sem listas, números por extenso quando soarem melhor), contexto de você, quando usar cada ferramenta, e respostas curtas por padrão, a menos que você peça detalhe.

### Configuração

```powershell
dotnet user-secrets set "Anthropic:ApiKey" "<chave>"   # dentro de src/EzioHost
dotnet user-secrets set "Anthropic:Model" "claude-opus-5-5"   # opcional
```

Também valerá a variável `ANTHROPIC_API_KEY`. Sem chave, o Ezio continua usando o Gemini como hoje.

## 5. Plano em fases

Cada fase entrega algo utilizável e testável sozinho.

| Fase | Entrega | Esforço |
|---|---|---|
| **1. Trocar o cérebro** | `ICerebro`, `CerebroClaude` com prompt de personalidade, Gemini como reserva. Os comandos de hoje ("acordar", "clima", "ler isso", "status") passam a responder pelo Claude. | Pequeno |
| **2. Modo conversa** | Frase "Ezio, vamos conversar", ciclo de ditado livre, histórico na sessão, encerramento por frase ou silêncio, fala em streaming, olhos e `CartaoConversa` refletindo a conversa. | Médio |
| **3. Ferramentas** | O Ezio passa a agir durante a conversa (música, volume, apps, anotações, clima, status, clipboard). | Médio |
| **4. Memória** | `memoria.md`, ferramenta `lembrar`, resumo da conversa anterior ao abrir uma nova. | Pequeno/médio |
| **5. Voz melhor** *(opcional)* | Reconhecimento de fala mais preciso (ex.: Whisper) e/ou voz neural no lugar da voz "Daniel" do Windows. Atrás de uma interface, para trocar sem mexer no resto. | Médio |
| **6. Ligação de verdade** *(opcional, decidir depois)* | Ligar para um número de telefone e falar com o Ezio. Ver seção 7. | Grande |

Testes: cada peça nova entra com testes xUnit no padrão do projeto. O `CerebroClaude` é testado com um `HttpMessageHandler` falso, sem gastar API.

## 6. Custos estimados

Uma fala típica: ~3 mil tokens de entrada (personalidade + memória + histórico, em grande parte em cache) e ~150 de saída.

| Modelo | Por fala | 50 falas/dia (~1.500/mês) |
|---|---|---|
| Claude Opus 5.5 (o mais capaz; padrão proposto) | ~US$ 0,005 a 0,015 | ~US$ 7 a 22/mês |
| Claude Sonnet 5.5 | ~metade do Opus | ~US$ 4 a 11/mês |
| Claude Haiku 5.5 (o mais rápido e barato) | centésimos de centavo | menos de US$ 1/mês |

Estimativas por preço de tabela; o uso real aparece no Console da Anthropic, onde dá para fixar um limite de gasto mensal. Haiku responde mais rápido, o que pesa em voz. Uma boa opção é Haiku na conversa do dia a dia e Opus quando você pedir algo mais elaborado, mas isso é uma decisão sua (ver seção 8).

## 7. Sobre "ligação"

Há duas leituras possíveis da ideia:

- **A. Conversa contínua no PC, como numa ligação** (fases 2 a 4): você fala, ele responde, sem repetir comandos. Viável, barato e seguro. **É o que eu recomendo fazer primeiro.**
- **B. Ligação telefônica real** (você liga do celular e o Ezio atende): é viável com um serviço de telefonia (ex.: Twilio: número virtual, cobrança por minuto), mas exige:
  - expor o EzioHost à internet (túnel ou servidor), com autenticação séria, porque o Ezio controla o seu PC;
  - fazer reconhecimento de fala e voz na nuvem (o áudio do telefone não passa pelo microfone do Windows);
  - custo fixo de número e por minuto, além da API.

  Sugiro deixar a B para depois de a A estar madura. Se o objetivo for "falar com o Ezio fora de casa", também dá para começar por algo mais simples: um chat por texto (ex.: Telegram) usando o mesmo `CerebroClaude`.

## 8. Decisões que preciso de você

1. **Modelo:** Opus 5.5 (mais inteligente), Haiku 5.5 (mais rápido e barato) ou os dois combinados?
2. **Ligação real (opção B):** entra no plano agora ou fica para depois da fase 4?
3. **Voz (fase 5):** a voz atual do Windows serve por enquanto, ou a troca por uma voz mais natural é prioridade?
4. **Gemini:** fica como reserva ou pode ser removido de vez?
5. **Conta na Anthropic:** você já tem uma conta no Console com créditos? É pré-requisito da fase 1.

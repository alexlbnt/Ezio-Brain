# Ezio no estilo Jarvis: fluidez, agenda e tarefas

> Status: **aprovado em 2026-12-12.** Decisões (respostas à seção 7):
> 1. Agenda: **Google Agenda** (conta Gmail).
> 2. Tarefas: **Google Tasks**.
> 3. Chamar: **"Ezio" seguido do pedido**, com janela de continuação.
> 4. Avisos proativos: **sim** (horário de silêncio a definir; padrão proposto 22h–7h).
> 5. Tratamento: **ora "Alex", ora "senhor"**.
> 6. Interromper o Ezio: **depois** (ele usa caixas de som).
> 7. Pesquisa na web: **incluir**.
> 8. "Pense com calma" (Sonnet 5.5): **sem resposta ainda**; fora até ele decidir.
>
> Ordem: A → B → C → D.
>
> Progresso: fase A implementada ("Ezio" sozinho ou com o pedido na mesma frase, bipe, janela de continuação de 8 s, cache de prompt, latência no log, tratamento Alex/senhor, ações lembradas no histórico) e validada por voz em 2026-12-19. Fase B pronta e validada por voz com a conta real em 2026-12-19 (consultar, marcar, corrigir, cancelar e concluir tarefas). App publicado no Google ("Em produção") e reconectado com chave nova em 2026-12-19; site em https://ezio-assistente.vercel.app. Falta pôr senha na API local.
>
> Ponto de partida: o plano anterior (`2026-12-12-ezio-claude-design.md`) está implementado. O Ezio já tem:
> - Claude Haiku como cérebro, com o Gemini de reserva.
> - Modo conversa.
> - Fala livre pelo Azure Speech.
> - Voz neural do Azure.
> - Ferramentas no PC (música, volume, abrir aplicativos, anotações, clima...).
> - Memória permanente.

## 1. O que separa o Ezio de hoje de um Jarvis

| Hoje | Jarvis | O que falta |
|---|---|---|
| Para falar livre, é preciso dizer "Ezio, vamos conversar" e esperar o "Pode falar". | Você fala "Ezio, ..." e ele responde direto. | Chamar pelo nome seguido de qualquer pedido. |
| Depois da resposta, ou você continua no modo conversa ou volta para as frases fixas. | A conversa flui: uma resposta puxa a próxima pergunta sem repetir o nome. | Uma janela curta em que ele continua ouvindo depois de responder. |
| Ele só fala quando é chamado. | Ele avisa: "Senhor, sua reunião começa em 10 minutos." | Avisos proativos (agenda, tarefas, briefing do dia). |
| Ele não conhece seus compromissos. | Ele lê e organiza a agenda. | Integração com a agenda e com uma lista de tarefas. |
| Ele dá respostas boas, mas reativas. | Ele sugere, antecipa e lembra do contexto. | Personalidade mais rica, contexto do dia no prompt e um modo de "pensar mais" quando o assunto pede. |
| Se ele está falando, você não consegue interromper. | Você pode cortá-lo. | Escutar enquanto fala, com cancelamento de eco. |

## 2. Fases propostas

### Fase A: fluidez (chamar pelo nome e continuar a conversa)

1. **"Ezio" seguido de qualquer pedido.**
   - O reconhecedor offline passa a aceitar também a palavra "Ezio" sozinha.
   - Ao ouvi-la, a ilha acende, toca um som curto (em vez de falar "Pode falar") e o Azure ouve o resto do pedido.
   - Exemplo: "Ezio... o que tenho amanhã?" vai direto para o Claude, sem passar pelo modo conversa.
   - As frases fixas que já existem ("ezio status", "ezio próxima música"...) continuam como atalho instantâneo e offline.
2. **Janela de continuação.**
   - Depois de responder, o Ezio continua ouvindo por cerca de 8 segundos sem precisar do nome.
   - Se você continuar falando, a conversa segue. Se não, ele volta a esperar o "Ezio".
   - O modo conversa explícito vira só um jeito de deixar essa janela aberta por mais tempo.
3. **Menos espera.**
   - Cache de prompt na API da Anthropic: a personalidade e as ferramentas ficam em cache, o que diminui a latência e o custo de cada fala.
   - Conexão HTTP aquecida.
   - Ajuste fino do silêncio que marca o fim da sua frase.
4. **Medir antes e depois.**
   - Cada turno grava no log quanto tempo levou para ouvir, para chegar a primeira palavra do Claude e para começar o áudio.
   - Assim a fluidez vira um número, não uma impressão.

### Fase B: agenda e tarefas

**Integração:** Google Agenda e Google Tasks, pelas APIs oficiais. Se a sua agenda for outra, veja a decisão 1.

**Configuração:**
- Uma única vez: você cria um projeto no Google Cloud e um cliente OAuth do tipo "Desktop". Eu te guio passo a passo, como fizemos com a Anthropic e o Azure.
- Na primeira vez, o Ezio abre o navegador para você autorizar.
- O acesso fica guardado criptografado (DPAPI do Windows) em `%LOCALAPPDATA%\Ezio`. Ele nunca vai para o repositório.
- Permissões mínimas: eventos da agenda e tarefas. Nada de e-mail, contatos ou Drive.

**Novas ferramentas para o Claude:**

| Ferramenta | Exemplo de pedido |
|---|---|
| `ver_agenda(de, ate)` | "O que tenho amanhã?", "Estou livre sexta à tarde?" |
| `criar_evento(titulo, inicio, duracao, local?, lembrete?)` | "Marca dentista terça às 15h." |
| `alterar_evento` / `cancelar_evento` | "Passa a reunião de segunda para as 10h." |
| `ver_tarefas` | "Quais tarefas tenho pendentes?" |
| `criar_tarefa(titulo, prazo?, notas?)` | "Anota como tarefa pagar o boleto até dia 20." |
| `concluir_tarefa` | "Já paguei o boleto, pode riscar." |

**Regras:**
- **Antes de criar, mudar ou apagar**, o Ezio repete o que entendeu e espera o seu "sim", no mesmo esquema do bloquear tela. Exemplo: "Marco 'Dentista' na terça, 16 de dezembro, das 15h às 16h. Confirma?"
- Ler a agenda não pede confirmação.
- **Contexto automático:** os compromissos de hoje e as tarefas que vencem hoje entram no contexto de cada conversa. Ele já sabe do seu dia sem precisar consultar.
- **Anotar, tarefa e lembrar continuam separados:**
  - "Anota" vai para o arquivo de anotações.
  - "Tarefa" vai para o Google Tasks.
  - "Lembra que..." vai para a memória do Ezio.
  - Pedidos com data e hora ("me lembra às 18h de...") viram evento com lembrete.

### Fase C: proatividade

> Implementada em 2026-12-19. Validados por voz: resumo do dia e aviso de compromisso. Ainda não vistos em uso real: espera durante uma chamada, lembrete das 17h com tarefa pendente e sugestões. Tarefas: um lembrete às 17h, porque o Google Tarefas só guarda o dia. Silêncio configurável em `Silencio:Inicio` e `Silencio:Fim` (padrão 22:00 e 07:00). Se o aviso esperar mais de 5 minutos depois do começo do compromisso, ele desiste.

1. **Briefing do dia.**
   - Na primeira interação do dia, ou ao dizer "Ezio acordar", ele resume: compromissos do dia, tarefas que vencem hoje e clima.
   - Exemplo: "Bom dia, Alex. Você tem duas reuniões hoje, a primeira às 10h. O boleto vence hoje. Goiânia está com 31 graus."
2. **Avisos falados.**
   - 10 minutos antes de cada compromisso.
   - Quando uma tarefa vencer.
   - Ele respeita horário de silêncio (por exemplo, das 22h às 7h) e fica quieto se o microfone estiver em uso por outro programa, como uma chamada no Discord ou no Meet.
3. **Ideias e sugestões.** A personalidade ganha uma instrução para, quando fizer sentido, sugerir algo útil sem ser invasivo. Exemplo: "Você tem uma janela livre às 14h; quer que eu bloqueie para estudar?"

### Fase D: conversa natural avançada

1. **Personalidade revisada no estilo Jarvis:**
   - educado com humor seco;
   - antecipa o próximo passo;
   - respostas curtas, que só se estendem quando você pede;
   - usa a memória e o contexto do dia;
   - forma de tratamento conforme a decisão 5.
2. **"Pense com calma".**
   - O Haiku continua sendo o padrão, pela velocidade.
   - Para pedidos difíceis (planejar a semana, ideias de projeto, explicar algo complexo), o Ezio passa para o **Claude Sonnet 5.5**, mais capaz e mais lento.
   - A troca acontece automaticamente ou quando você pede ("Ezio, pensa com calma...").
3. **Interromper o Ezio (barge-in).**
   - Ele continua ouvindo enquanto fala. Se você falar por cima, ele para e escuta.
   - Exige cancelamento de eco: o SDK do Azure tem o Microsoft Audio Stack para isso.
   - É a parte mais delicada do plano: com caixas de som, o eco da própria voz pode enganá-lo. Com fone de ouvido funciona melhor.
4. **Pesquisa na web (opcional).**
   - Usa a ferramenta de busca da Anthropic, para perguntas sobre fatos atuais: notícias, preços, resultados.
   - Custo à parte (seção 5). A disponibilidade no Haiku precisa ser confirmada.

## 3. Ordem sugerida

**A → B → C → D.**
- A fluidez (A) é o que você mais sente no dia a dia e prepara o terreno para o resto.
- A agenda (B) é o pedido principal.
- A proatividade (C) depende da agenda.
- A fase D tem as partes mais arriscadas, como a interrupção. Por isso fica por último.

Cada fase segue o padrão das anteriores:
- testes automáticos sem gastar API;
- publicação;
- validação por voz com você;
- commit só quando você pedir.

## 4. O que muda na arquitetura

- **`Servicos/Google/`** (novo):
  - autenticação OAuth com token criptografado;
  - clientes da Agenda e do Tasks, atrás de interfaces para os testes usarem versões falsas.
- **`Ferramentas`:** as novas ferramentas de agenda e tarefas, com confirmação obrigatória para escrever.
- **`Voz/`:**
  - estado "chamado pelo nome" e janela de continuação;
  - som de "estou ouvindo";
  - medição de latência.
  - Para a interrupção (fase D), a escuta passa a rodar em paralelo à fala.
- **`Servicos/Avisos`** (novo, fase C):
  - um serviço que olha a agenda a cada minuto e agenda as falas proativas;
  - ele respeita o horário de silêncio e o microfone em uso.
- **`PersonalidadeEzio`:** prompt revisado e contexto do dia (agenda, tarefas, clima, memória).

## 5. Custos

| Item | Custo |
|---|---|
| Google Agenda e Tasks (APIs) | Grátis para uso pessoal |
| Claude Haiku 5.5 | Centavos por mês no seu uso; o cache de prompt reduz ainda mais |
| Claude Sonnet 5.5 (só no "pense com calma") | ~20 vezes o Haiku por fala; com uso ocasional, poucos dólares por mês |
| Azure Speech (fala e reconhecimento) | Nível gratuito: 5 h de reconhecimento e 0,5 milhão de caracteres de voz neural por mês |
| Pesquisa na web (opcional) | US$ 10 a cada 1.000 buscas, mais os tokens |

## 6. Privacidade e segurança

- **Dados enviados:** os títulos e horários dos seus compromissos passam a ir para a API da Anthropic como parte da conversa, do mesmo jeito que o que você fala hoje.
- **Credenciais:** os tokens do Google ficam só no seu PC, criptografados.
- **Confirmação:** nenhuma alteração na agenda acontece sem o seu "sim" falado.
- **Lista fechada:** a lista de ferramentas continua fechada. O Ezio não ganha acesso a e-mail, arquivos ou comandos livres.

## 7. Decisões para você

1. **Qual agenda?** Google Agenda, da sua conta Gmail (recomendado), ou Outlook / Microsoft 365?
2. **Onde ficam as tarefas?** Google Tasks (recomendado; aparece na própria Agenda e no celular), ou como eventos na agenda?
3. **Como chamar o Ezio?** "Ezio" seguido do pedido, com janela de continuação (recomendado), ou manter o "Ezio, vamos conversar"?
4. **Avisos proativos?** Sim, com horário de silêncio (qual?), ou só quando você pergunta?
5. **Tratamento:** ele te chama de "Alex" (como hoje) ou de "senhor", no estilo Jarvis?
6. **Interromper o Ezio (fase D):** vale o esforço agora? Você usa caixas de som ou fone de ouvido?
7. **Pesquisa na web:** incluir?
8. **"Pense com calma" com o Sonnet 5.5:** incluir?

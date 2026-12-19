# Conectar o Ezio ao Google Agenda e ao Google Tarefas

Você faz isto uma vez. Não mande a chave, nem prints que a mostrem, para ninguém.

1. **Criar o acesso.** Abra <https://console.cloud.google.com/auth/overview/personal> com a conta Google da sua agenda.
   - Escolha criar um projeto novo.
   - Em tipo de aplicativo, escolha **App para computador** (*Desktop app*).
   - Leia e aceite os termos, e continue.
   - Na janela "Cliente OAuth criado", clique em **Baixar JSON**. A chave inteira só aparece nessa hora.
2. **Ativar as duas APIs.** Com o mesmo projeto selecionado no topo da página, clique em **Ativar** em cada uma:
   - <https://console.cloud.google.com/apis/library/calendar-json.googleapis.com>
   - <https://console.cloud.google.com/apis/library/tasks.googleapis.com>
3. **Guardar a chave no PC.** Na pasta do projeto, rode `.\configurar-google.ps1`. Ele pega o JSON da pasta Downloads e guarda a chave nos user-secrets, fora do repositório, sem mostrá-la. Depois, apague o JSON.
4. **Autorizar.** Feche e abra o Ezio e diga "Ezio, conecta a minha conta Google". No navegador, escolha a conta e permita **Agenda** e **Tarefas**.

O modo pessoal só aceita a conta que criou o projeto, e não pode ser mudado depois. Segundo o Google, ele não tem a autorização que vence em 7 dias, comum em aplicativos em teste.

## O que o Ezio pode fazer

- Ver e mudar eventos da sua agenda principal, e as tarefas da sua lista padrão. Não acessa e-mail, contatos nem Drive.
- Toda mudança é lida em voz alta e só acontece depois do seu "sim".
- Títulos, horários e locais consultados vão para a API da Anthropic como parte da conversa, e os de hoje entram no contexto de toda conversa. Se o Claude falhar, o Gemini (reserva) recebe o mesmo texto. As respostas faladas passam pelo Azure Speech.

## Desconectar

Remova o acesso em <https://myaccount.google.com/connections>. O token fica em `%LOCALAPPDATA%\Ezio\google.dat`, criptografado para o seu usuário do Windows; apagar o arquivo também desconecta.

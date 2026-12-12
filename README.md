# 🦅 Ezio Project

O Ezio é um assistente pessoal inteligente que integra software desktop e hardware IoT para criar uma experiência imersiva de controle e monitoramento.

## 🚀 Funcionalidades

### 🖥️ Desktop (C#)
- **IA Generativa:** Usa o Google Gemini para respostas inteligentes e sarcásticas.
- **Comandos de Voz:** Reconhecimento de fala do Windows (offline, pt-BR) para mídia, abertura de apps e automação.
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
# Chave do Gemini (obrigatória para as respostas da IA)
dotnet user-secrets set "Gemini:ApiKey" "<sua-chave>"

# Opcional: outro modelo (padrão: gemini-3.5-flash-lite)
dotnet user-secrets set "Gemini:Model" "<modelo>"

# Recomendado: token da API do relógio
dotnet user-secrets set "Ezio:ApiToken" "<um-segredo>"

dotnet run --project src/EzioHost
```

Também valem as variáveis de ambiente `GEMINI_API_KEY` e `EZIO_API_TOKEN`.
Para o ditado das anotações, ligue **Reconhecimento de fala online** em Configurações > Privacidade e segurança > Fala.
Para ver o que o reconhecedor capta, rode com `EZIO_DEBUG_VOZ=1`.

## 🔌 API (porta 5000)

| Método | Rota             | Descrição                                   |
|--------|------------------|---------------------------------------------|
| GET    | `/api/status`    | CPU, RAM livre, hora, interação e música    |
| POST   | `/api/next`      | Próxima música                              |
| POST   | `/api/anterior`  | Música anterior                             |
| POST   | `/api/playpause` | Tocar / pausar                              |

Com `Ezio:ApiToken` configurado, toda chamada precisa do header `X-Ezio-Token: <segredo>`; sem ele, a resposta é `401`.
Sem token configurado a API fica aberta para a rede local (um aviso aparece no console).

## 🗂️ Estrutura do projeto

```
Ezio-Brain/
├── EzioHost.sln
├── src/
│   └── EzioHost/
│       ├── Program.cs              # Lê a configuração e monta as peças
│       ├── EstadoEzio.cs           # Última interação por voz (lida pelo /api/status)
│       ├── Api/
│       │   └── RelogioApi.cs       # Endpoints do relógio e filtro do token
│       ├── Servicos/
│       │   ├── Gemini.cs           # Chamadas ao Gemini
│       │   ├── Clima.cs            # Temperatura de Goiânia (Open-Meteo)
│       │   └── Anotacoes.cs        # Arquivo de anotações (ezio_memoria.txt)
│       ├── Sistema/
│       │   ├── WindowsNativo.cs    # Bloqueio de tela e teclas de mídia/volume
│       │   ├── MonitorSistema.cs   # CPU e RAM
│       │   ├── Spotify.cs          # Música atual pelo título da janela
│       │   └── AreaTransferencia.cs # Texto copiado
│       └── Voz/
│           ├── FrasesVoz.cs        # Frases aceitas → comando interno
│           ├── Ouvido.cs           # Escuta contínua, vigia de travamento e ditado
│           ├── ExecutorComandos.cs # O que cada comando faz
│           └── Fala.cs             # Síntese de voz
└── tests/
    └── EzioHost.Testes/            # Testes xUnit (dotnet test)
```

**Para adicionar um comando de voz:** inclua a frase em `src/EzioHost/Voz/FrasesVoz.cs` e trate o comando interno no `switch` de `src/EzioHost/Voz/ExecutorComandos.cs`.

## 🛠️ Tecnologias Utilizadas

- **Linguagens:** C#, C++ (Arduino)
- **Hardware:** ESP8266, SH1106 OLED, NeoPixel
- **APIs:** Google Gemini AI, Open-Meteo, Windows Speech (WinRT), Windows Native APIs

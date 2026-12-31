# Launcher nativo para Windows — Especificação técnica

Dec 9, 2026 · @Lucas Ferreira

## Visão geral

O Spot (nome provisório) é um launcher pessoal para Windows 11, construído em WinUI 3. Ele abre com a tecla Win e encontra, numa só caixa de busca, apps, configurações, arquivos locais e do M365, faz contas e roda comandos de terminal mostrando a saída ali mesmo.

**Princípios**

- **Parecer nativo:** mesmo material (Mica/Acrylic), tipografia (Segoe UI Variable), ícones (Fluent) e cantos do menu Iniciar. Quem olha não deve perceber que é um app de terceiro.
- **Abrir na hora:** a janela aparece em até 100 ms depois da tecla e o primeiro resultado em até 50 ms depois de cada caractere digitado.
- **Teclado primeiro:** tudo se faz sem mouse; o mouse funciona, mas é secundário.
- **Uso pessoal:** feito para um usuário só, numa máquina corporativa, sem servidor próprio nem telemetria.

**Escopo da versão 1**

- Apps instalados (Win32 e Store) e páginas de Configurações
- Arquivos locais por nome e uma lista de recentes
- Arquivos do OneDrive, SharePoint e Teams via Microsoft Graph
- Ações rápidas: calculadora, conversões, histórico da área de transferência, busca na web
- Comandos de terminal com retorno (saída na própria janela)
- Abrir com a tecla Win, mantendo os atalhos Win+letra do sistema

**Fora de escopo na versão 1**

- Busca no conteúdo dos arquivos (só pelo nome)
- Loja ou sistema de plugins de terceiros
- Sincronização entre máquinas
- Chat com IA
- Gerenciamento de janelas (snap, redimensionar)

## Requisitos funcionais

A versão 1 tem 25 requisitos em seis grupos. A coluna Fase diz em qual etapa do roadmap cada um entra.

| ID | Requisito | Fase |
| --- | --- | --- |
| **Ativação** |  |  |
| RF-01 | Pressionar e soltar a tecla Win sozinha abre ou fecha o Spot | 1 |
| RF-02 | Win + qualquer outra tecla (Win+E, Win+D, Win+Shift+S…) continua indo para o Windows | 1 |
| RF-03 | Ctrl+Esc abre o menu Iniciar original, como saída de emergência | 1 |
| RF-04 | Um atalho alternativo (padrão Alt+Space) abre o Spot quando o hook da tecla Win estiver desligado | 1 |
| RF-05 | Esc ou clique fora fecha a janela e devolve o foco ao app anterior | 1 |
| **Apps e Configurações** |  |  |
| RF-06 | Lista todos os apps instalados (atalhos do menu Iniciar e apps da Store) com ícone | 1 |
| RF-07 | Busca as páginas de Configurações por nome e sinônimo em português ("wifi", "bluetooth", "tela") | 1 |
| RF-08 | Ações por item: abrir, abrir como administrador, abrir local do arquivo, fixar | 1 |
| **Arquivos** |  |  |
| RF-09 | Busca arquivos e pastas por nome nas pastas configuradas (padrão: perfil do usuário e OneDrive local) | 2 |
| RF-10 | Com a caixa vazia, mostra a seção Recomendações com os arquivos abertos recentemente | 2 |
| RF-11 | Ações por arquivo: abrir, abrir com, copiar caminho, mostrar no Explorer | 2 |
| **M365 / Teams** |  |  |
| RF-12 | Busca arquivos do OneDrive, SharePoint e Teams via Microsoft Graph, com login da conta corporativa | 3 |
| RF-13 | Mostra arquivos recentes e compartilhados comigo do M365 nas Recomendações, com quem editou por último | 3 |
| RF-14 | Abre o arquivo no app do Office instalado ou no navegador | 3 |
| **Ações rápidas** |  |  |
| RF-15 | Calculadora inline ("12\*7,5+3"), com resultado copiável ao pressionar Enter | 1 |
| RF-16 | Conversões de unidade e moeda ("10 km em mi", "100 usd em brl") | 2 |
| RF-17 | Histórico da área de transferência com busca (prefixo "cb ") | 2 |
| RF-18 | Busca na web pelo texto digitado, como último resultado sempre disponível | 1 |
| RF-19 | Comandos de sistema: bloquear, suspender, reiniciar, desligar, esvaziar lixeira (com confirmação nos destrutivos) | 1 |
| RF-25 | Reconhece endereços digitados ("youtube.com") e os abre direto no navegador padrão | 1 |
| **Terminal** |  |  |
| RF-20 | Prefixo ">" roda o texto como comando no shell padrão (PowerShell 7, senão Windows PowerShell) | 2 |
| RF-21 | A saída aparece em tempo real num painel dentro da janela, com cores ANSI | 2 |
| RF-22 | O painel mostra código de saída e duração; Ctrl+C interrompe; Ctrl+Enter abre o comando no Windows Terminal | 2 |
| RF-23 | Histórico de comandos navegável com seta para cima, e comandos favoritos com apelido | 2 |
| RF-24 | Prefixos configuráveis por shell: ">" PowerShell, "cmd>" cmd, "wsl>" WSL | 3 |

## Experiência e visual

O Spot reaproveita o layout do menu Iniciar do Windows 11: caixa de busca no topo, Fixados no meio e Recomendações embaixo. Começou a digitar, as duas seções dão lugar aos resultados.

&#91;embedded content: janela do Spot · estado vazio\]

Ao digitar, Fixados e Recomendações dão lugar à lista de resultados; com ">" no início, a área vira o painel do terminal.

**Estados da janela**

| Estado | Quando | O que aparece |
| --- | --- | --- |
| Vazio | Logo ao abrir | Fixados (até 12 ícones em grade) e Recomendações (até 6 itens recentes, locais e do M365) |
| Buscando | Ao digitar | Lista de até 8 resultados agrupados (Melhor resultado, Apps, Configurações, Arquivos, M365, Ações); um painel de detalhes à direita mostra o caminho e as ações do item selecionado |
| Ação inline | Conta, conversão | O resultado aparece como primeiro item, em fonte grande |
| Terminal | Texto começa com ">" | A lista vira um painel de saída de altura variável, com a linha de comando fixa no topo |
| Login M365 | Primeiro uso do Graph | Item "Entrar com a conta Microsoft" que abre o login do sistema (WAM) |

**Dimensões e materiais**

| Elemento | Valor |
| --- | --- |
| Largura da janela | 640 px (escala com o DPI) |
| Posição | Centralizada horizontalmente, a 25% do topo do monitor onde está o cursor |
| Fundo | Acrylic do sistema (DesktopAcrylicBackdrop); Mica como alternativa se a transparência estiver desligada |
| Cantos | Arredondados pelo sistema (DWMWCP\_ROUND, 8 px) |
| Fonte | Segoe UI Variable: busca 20 px, títulos 14 px, detalhes 12 px |
| Ícones | Segoe Fluent Icons para ações; ícone real do app ou do tipo de arquivo nos resultados |
| Cor de destaque | Cor de ênfase do Windows (SystemAccentColor) |
| Tema | Segue claro/escuro do sistema automaticamente |
| Animação | Entrada com fade + deslize de 8 px em 150 ms; desligada se "Efeitos de animação" estiver desligado |

**Teclado**

| Tecla | Ação |
| --- | --- |
| ↑ ↓ | Navegar nos resultados |
| Enter | Ação principal (abrir, copiar resultado, rodar comando) |
| Ctrl+Enter | Ação secundária (como administrador, abrir no Windows Terminal) |
| Tab | Abrir o painel de ações do item |
| Ctrl+C | Copiar caminho ou resultado; no terminal, interromper |
| Ctrl+1…9 | Abrir o Fixado de mesma posição |
| Esc | Limpar a busca; segundo Esc fecha |

## Arquitetura

O Spot é um único processo .NET que fica na bandeja do sistema desde o login, com a janela já criada e escondida. Cada fonte de resultados é um provedor independente; o motor de busca consulta todos em paralelo e mistura as respostas por pontuação.

&#91;embedded content: componentes · 2 gatilhos, 1 motor, 6 provedores\]

A tecla Win e o Alt+Space só mostram a janela; toda consulta passa pelo motor, que cancela a anterior a cada tecla e grava no histórico o que foi aberto.

**Stack**

| Camada | Escolha | Motivo |
| --- | --- | --- |
| Linguagem | C# 13 / .NET 10 | LTS atual; mesmo ecossistema do PowerToys e do Windows App SDK |
| UI | WinUI 3 (Windows App SDK 1.8+) | Controles e materiais Fluent nativos, os mesmos do shell do Windows 11 |
| MVVM | CommunityToolkit.Mvvm | Geração de código para bindings, sem reflexão |
| Interop Win32 | CsWin32 | Gera as assinaturas P/Invoke (hooks, DWM, shell) tipadas e prontas para AOT |
| Armazenamento local | SQLite (Microsoft.Data.Sqlite) | Índice de arquivos, histórico de uso, cache do Graph |
| Graph | Microsoft.Graph SDK + MSAL com broker WAM | Login com a conta já conectada no Windows, sem pedir senha |
| Terminal | ConPTY (CreatePseudoConsole) | Saída com cores e programas interativos como num terminal real |
| Empacotamento | MSIX assinado | Instalação limpa, atualização e identidade de pacote |

**Contrato de um provedor**

```csharp
public interface IResultProvider
{
    string Id { get; }
    string? Prefix { get; }          // ">" no terminal, "cb " no clipboard; null = busca geral
    TimeSpan Budget { get; }         // tempo máximo antes de o motor seguir sem ele
    IAsyncEnumerable<Result> QueryAsync(Query query, CancellationToken ct);
}
```

Cada tecla digitada cancela a consulta anterior (CancellationToken) e dispara uma nova. Provedores locais têm orçamento de 30 ms; o Graph, 400 ms, e seus resultados entram na lista quando chegam, sem empurrar o item selecionado.

**Ranking**

A pontuação final de cada resultado soma três partes:

1. **Correspondência do texto** (0–100): prefixo exato > início de palavra > iniciais ("vsc" → Visual Studio Code) > busca aproximada.
2. **Frequência e recência** (0–50): quantas vezes o item foi aberto, com decaimento de 7 dias, guardado no SQLite.
3. **Aprendizado por consulta** (0–30): se "tea" já levou ao Teams três vezes, o Teams sobe para essa consulta.

Empates seguem a ordem de grupo: Apps, Configurações, Arquivos locais, M365, Ações.

## Detalhamento técnico por módulo

Cada módulo abaixo lista as APIs do Windows que usa e a decisão tomada quando havia mais de um caminho.

### Tecla Win (KeyboardHook)

O Windows não tem forma oficial de trocar o menu Iniciar, então o Spot intercepta a tecla com um hook de teclado de baixo nível. É a mesma técnica do AutoHotkey e do Open-Shell.

1. `SetWindowsHookEx(WH_KEYBOARD_LL)` numa thread dedicada, com loop de mensagens próprio.
2. Win pressionada: o evento passa normalmente e o hook marca "Win sozinha = sim".
3. Qualquer outra tecla com Win ainda pressionada: marca "Win sozinha = não" e deixa passar, para Win+E, Win+D etc. funcionarem.
4. Win solta com "Win sozinha = sim": antes de deixar o key-up passar, injeta via `SendInput` uma tecla neutra (virtual key 0xE8, não atribuída). O Windows entende que houve uma combinação e não abre o Iniciar. Então o hook avisa a thread da UI para mostrar o Spot.
5. O callback só marca flags e posta uma mensagem; nada de trabalho pesado. Se ele demorar além do `LowLevelHooksTimeout`, o Windows remove o hook silenciosamente, então um watchdog reinstala o hook se ele parar de receber eventos.
6. Trazer a janela para frente: `SetForegroundWindow` logo após o `SendInput` (o processo acabou de gerar entrada, o que costuma liberar a troca de foco); se falhar, `AttachThreadInput` com a thread da janela em primeiro plano.

**Limitação:** um processo sem elevação não recebe as teclas quando um app rodando como administrador está em primeiro plano (isolamento UIPI). Nesse caso a tecla Win abre o Iniciar original, e o Alt+Space continua como alternativa.

### Janela (ShellWindow)

- `AppWindow` com `OverlappedPresenter` sem barra de título, sem redimensionar, sempre no topo.
- Estilo estendido `WS_EX_TOOLWINDOW`, para não aparecer no Alt+Tab nem na barra de tarefas.
- `DesktopAcrylicController` para o fundo e `DwmSetWindowAttribute(DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND)` para os cantos.
- A janela é criada no login e só escondida/mostrada. Perder o foco (`WindowActivated` com estado Deactivated) a esconde.

### Apps (AppsProvider)

- Enumera a pasta virtual `shell:AppsFolder` (FOLDERID\_AppsFolder) via `IShellItem`: ela já junta apps Win32 e da Store, com o mesmo nome que aparece no Iniciar.
- Abre apps da Store por `IApplicationActivationManager.ActivateApplication(AUMID)` e Win32 por `ShellExecuteEx`; "como administrador" usa o verbo `runas`.
- Ícones por `IShellItemImageFactory.GetImage`, em cache no disco.
- Atualiza a lista com `FileSystemWatcher` nas pastas do menu Iniciar (usuário e ProgramData) e com eventos do `PackageCatalog` para apps da Store.

### Configurações (SettingsProvider)

- Tabela JSON embarcada com cerca de 200 URIs `ms-settings:` (ex.: `ms-settings:network-wifi`, `ms-settings:bluetooth`, `ms-settings:display`), cada uma com nome em português e sinônimos.
- Itens do Painel de Controle clássico por `shell:::{GUID}` (ex.: Programas e Recursos, Opções de Energia).

### Arquivos locais (FilesProvider)

Decisão: índice próprio, limitado às pastas configuradas, em SQLite com FTS5 (tokenizador trigram). Ler o USN Journal do NTFS daria cobertura do disco inteiro, mas exige abrir o volume com privilégio de administrador.

- Varredura inicial com `FindFirstFileEx` (`FIND_FIRST_EX_LARGE_FETCH`) numa thread de baixa prioridade; pastas como `node_modules`, `.git`, `bin` e `obj` ficam de fora por padrão.
- Atualização incremental com `FileSystemWatcher`, mais uma revarredura leve a cada 6 horas para cobrir eventos perdidos.
- Em paralelo, consulta o índice do Windows Search (provedor OLE DB `Search.CollatorDSO`, tabela `SystemIndex`) para pastas fora do índice próprio, com orçamento curto.

**Recentes**: atalhos em `%APPDATA%\Microsoft\Windows\Recent` e a lista de recentes do Office no registro (`HKCU\Software\Microsoft\Office\16.0\<App>\User MRU`), que inclui os arquivos do SharePoint/OneDrive abertos no Word, Excel e PowerPoint.

### M365 / Teams (GraphProvider)

- Login: MSAL com broker WAM, que usa a conta corporativa já conectada no Windows, sem nova senha. Permissões delegadas: `User.Read`, `Files.Read.All`, `Sites.Read.All`.
- Busca: Microsoft Search API (`POST /search/query` com `entityTypes: ["driveItem"]`), que cobre OneDrive, SharePoint e os arquivos dos canais do Teams.
- Recentes: **não usar** `/me/drive/recent` nem `/me/drive/sharedWithMe`. A Microsoft descontinuou as duas e elas deixam de retornar dados depois de novembro de 2026 ([recent](https://learn.microsoft.com/graph/api/drive-recent?view=graph-rest-1.0), [sharedWithMe](https://learn.microsoft.com/graph/api/drive-sharedwithme)). Em vez disso, as Recomendações combinam a lista de recentes do Office (acima) com uma consulta da Search API ordenada por modificação.
- Cache dos resultados no SQLite por 10 minutos; o token fica no cache protegido do MSAL (DPAPI), nunca em texto puro.
- Pré-requisito: um registro de aplicativo no Entra ID do tenant corporativo (ver Riscos).

### Ações rápidas (QuickActionsProvider)

- **Calculadora:** parser próprio de expressões com `decimal`, aceitando vírgula decimal (pt-BR), parênteses, %, ^ e funções básicas (sqrt, round).
- **Conversões:** unidades por tabela local; moeda pela API de câmbio PTAX do Banco Central (Olinda), com cache diário e aviso de data da cotação.
- **Área de transferência:** `AddClipboardFormatListener` (Win32), guardando até 200 itens de texto no SQLite. Ignora conteúdo marcado pelos gerenciadores de senha com o formato `ExcludeClipboardContentFromMonitorProcessing`.
- **Comandos de sistema:** `LockWorkStation`, `SetSuspendState`, `ExitWindowsEx`, `SHEmptyRecycleBin`; os destrutivos pedem confirmação com Enter.

### Endereços (WebSearchProvider)

Decide localmente se o texto é um endereço; a busca na web continua como último item. Regras, casos de teste e critérios de aceite em [spec-enderecos-e-busca.md](spec-enderecos-e-busca.md).

### Terminal (TerminalProvider)

- `CreatePseudoConsole` (ConPTY) com `pwsh.exe` (ou `powershell.exe` se o PowerShell 7 não existir), passando o comando com `-NoLogo -NoProfile -Command`.
- A saída é lida em streaming e as sequências ANSI/VT são convertidas em trechos coloridos num `RichTextBlock` virtualizado, com limite de 5.000 linhas.
- Diretório de trabalho: a pasta do usuário, ou a última usada (configurável). Rodar `cd` muda esse diretório para os próximos comandos.
- Ctrl+C manda o sinal de interrupção ao processo; fechar a janela com comando rodando pergunta se deve encerrar ou deixar em segundo plano.
- Nada roda sem Enter. Histórico e favoritos ficam no SQLite local.

## Requisitos não funcionais

As metas abaixo valem para um notebook corporativo comum (Windows 11, SSD, 16 GB de RAM) e são medidas com o Spot já rodando na bandeja.

| ID | Categoria | Requisito | Meta |
| --- | --- | --- | --- |
| RNF-01 | Desempenho | Tempo da tecla Win solta até a janela visível | ≤ 100 ms |
| RNF-02 | Desempenho | Tempo de uma tecla digitada até os resultados locais | ≤ 50 ms |
| RNF-03 | Desempenho | Memória em repouso, janela escondida | ≤ 120 MB |
| RNF-04 | Desempenho | CPU em repouso | ≈ 0% (sem polling; só eventos) |
| RNF-05 | Desempenho | Varredura inicial de 500 mil arquivos | ≤ 3 min, em prioridade baixa |
| RNF-06 | Confiabilidade | Hook da tecla Win reinstalado se cair | Watchdog a cada 5 s |
| RNF-07 | Confiabilidade | Falha num provedor não derruba a busca | Provedor isolado com try/catch e orçamento de tempo |
| RNF-08 | Segurança | Roda sem privilégio de administrador | Obrigatório |
| RNF-09 | Segurança | Token do Graph guardado com proteção do sistema | Cache do MSAL com DPAPI |
| RNF-10 | Segurança | Comando de terminal só roda com Enter explícito | Obrigatório |
| RNF-11 | Privacidade | Nenhum dado sai da máquina, fora as chamadas ao Graph e à PTAX | Sem telemetria |
| RNF-12 | Privacidade | Histórico da área de transferência pode ser pausado e apagado | Um comando cada |
| RNF-13 | Acessibilidade | Funciona com Narrador e alto contraste | Nomes de automação em todos os itens |
| RNF-14 | Compatibilidade | Windows 11 23H2 ou mais novo, x64 e ARM64 | Obrigatório |

**Ambiente corporativo e distribuição**

- Empacotar como **MSIX assinado**. Um executável sem assinatura tende a ser bloqueado pelo SmartScreen, pelo antivírus/EDR ou pelo AppLocker.
- O certificado pode ser um de assinatura de código da empresa (se a TI emitir) ou um autoassinado instalado como confiável na máquina, só para uso pessoal.
- Atualizações pelo arquivo `.appinstaller` apontando para uma pasta do OneDrive pessoal ou uma release no GitHub privado.
- Inicialização com o Windows pela extensão `windows.startupTask` do manifesto MSIX, que o usuário pode desligar em Configurações > Apps > Inicialização.
- Publicar com trimming e ReadyToRun (ou Native AOT, se as dependências permitirem) para reduzir memória e tempo de início.

## Riscos e mitigações

Os dois maiores riscos são corporativos, não técnicos: o EDR marcar o hook de teclado como suspeito e o tenant não permitir o registro do app no Entra ID. Os dois devem ser verificados antes da fase 1.

| Risco | Probabilidade | Impacto | Mitigação |
| --- | --- | --- | --- |
| EDR/antivírus marca o hook de teclado global (comportamento parecido com keylogger) | Alta | Alto: o app é bloqueado ou gera alerta para a segurança | Assinar o pacote; o hook não grava nem envia teclas; falar antes com a TI de segurança; o Alt+Space via `RegisterHotKey` dispensa hook |
| Tenant não permite consentimento do usuário para `Files.Read.All`/`Sites.Read.All` | Alta | Médio: sem busca no M365 pela nuvem | Pedir à TI o registro do app com consentimento de administrador; enquanto isso, cobrir pela pasta sincronizada do OneDrive e pela lista de recentes do Office |
| Política de instalação (AppLocker/Intune) bloqueia MSIX de fora da loja da empresa | Média | Alto | Confirmar a política antes; alternativa: pedir inclusão no portal da empresa |
| Atualização do Windows muda o comportamento da tecla Win ou do Iniciar | Média | Médio | Detectar quando a tecla neutra falha (Iniciar abriu junto) e cair automaticamente para o Alt+Space, avisando |
| App elevado em primeiro plano não repassa teclas (UIPI) | Certa | Baixo | Aceito: o Iniciar original abre; documentado |
| APIs do Graph mudam ou são descontinuadas (como recent/sharedWithMe em 2026) | Média | Médio | Provedor do Graph isolado atrás da interface; depender só da Search API |
| Indexação própria pesa no disco ou na bateria | Baixa | Médio | Prioridade de I/O baixa, pausa na bateria abaixo de 20%, exclusões configuráveis |
| Terminal com comandos interativos (pedem entrada) trava o painel | Média | Baixo | Detectar espera por entrada e oferecer Ctrl+Enter para abrir no Windows Terminal |

## Roadmap

O projeto tem quatro fases e leva de 8 a 10 semanas para um desenvolvedor .NET trabalhando parte do tempo. As durações são estimativas. Cada fase só começa quando o critério de pronto da anterior for atendido.

&#91;embedded content: roadmap · 4 fases, 4 portões\]

A fase 0 decide se a tecla Win e o Graph são viáveis na rede da empresa; se o EDR barrar o hook, o projeto segue só com o Alt+Space.

## Fontes

- [Microsoft Graph — drive: recent (aviso de descontinuação)](https://learn.microsoft.com/graph/api/drive-recent?view=graph-rest-1.0)
- [Microsoft Graph — drive: sharedWithMe (aviso de descontinuação)](https://learn.microsoft.com/graph/api/drive-sharedwithme)

# Spot

Launcher pessoal para Windows 11 (WinUI 3 / .NET 10). Abre com a tecla Win (ou Alt+Space) e busca apps, configurações,
arquivos (inclusive em pendrives e HDs/SSDs externos conectados), OneDrive/SharePoint/Teams, calculadora, conversões, histórico da área de transferência abre endereços digitados no navegador e roda comandos
(PowerShell, `cmd>` e `wsl>`) num painel embutido.

A especificação está em [`docs/especificacao-tecnica.md`](docs/especificacao-tecnica.md).

## Instalar

1. Baixe os arquivos da [última release](../../releases/latest): `Spot.msix`, `Spot.cer` e `Install.ps1`.
2. Num PowerShell **como administrador**, na pasta dos arquivos: `.\Install.ps1`

O pacote é assinado com um certificado autoassinado (publicado junto na release). O `Install.ps1` confia nesse certificado
**no seu computador** e instala o pacote; leia o script antes de rodar. Para remover: `Get-AppxPackage Spot.Launcher | Remove-AppxPackage`.

## Atalhos

| Tecla | Ação |
| --- | --- |
| Win (sozinha) / Alt+Space | abre e fecha |
| Enter / Ctrl+Enter | ação principal / secundária |
| Ctrl+K | painel de ações do item (abrir como administrador, abrir com…, fixar…) |
| `>` · `cmd>` · `wsl>` | comando no PowerShell, cmd ou WSL |
| `cb ` | histórico da área de transferência |

## Configuração

`%LOCALAPPDATA%\Spot\config.json` (criado na primeira execução): prefixos de terminal, pastas indexadas e o registro do app no Entra ID
(`m365.clientId` / `m365.tenantId`) para a busca no Microsoft 365. Sem `clientId`, o M365 fica desligado.

### Endereços e busca na web

Um texto como `youtube.com`, `localhost:4200` ou `github.com/usuario` abre direto no navegador; Ctrl+Enter pesquisa o texto
em vez de abrir. O buscador padrão é o Bing e pode ser trocado:

```json
{ "web": { "searchUrl": "https://www.google.com/search?q={texto}" } }
```

### Unidades externas

Pendrives e discos externos são indexados enquanto estiverem conectados. O Spot confere as unidades a cada 5 s e varre a nova em
segundo plano. Ao desconectar, os arquivos continuam na busca como resultados **offline** ("NOME (desconectada)", abaixo dos
disponíveis); Enter copia o último caminho conhecido. Cada volume é reconhecido pelo número de série, então mudar a letra da
unidade não deixa resultados antigos nem perde o que já foi indexado.

Opções em `config.json` (todas opcionais):

| Opção | Padrão | O que faz |
| --- | --- | --- |
| `indexExternalDrives` | `true` | chave geral; desligada, apaga do índice o que já foi indexado de unidades externas |
| `indexRemovableDrives` | `true` | pendrives e cartões de memória |
| `indexFixedDrives` | `true` | HDs e SSDs externos (o Windows os trata como discos fixos) |
| `ignoredVolumes` | `[]` | volumes que nunca entram: número de série (ex.: `"A1B2C3D4"`) ou nome da unidade; o que já havia dele é apagado |
| `offlineRetentionDays` | `0` | esquece unidades desconectadas há mais de N dias (`0` = guardar para sempre) |
| `showOfflineResults` | `true` | mostra na busca os arquivos de unidades desconectadas |

## Desenvolvimento

```powershell
dotnet test tests/Spot.Core.Tests --filter "Category!=Live"
dotnet build src/Spot.App -c Debug -p:Platform=x64
```

Requer o SDK do .NET 10 e o Windows 11. O pacote MSIX local é gerado por `packaging/build-msix.ps1`.

## Releases

Uma tag `vX.Y.Z` dispara o workflow de release: compila, testa, empacota o MSIX x64, assina e publica na página de releases.
A branch `main` é protegida: mudanças entram por pull request com o CI (`build`) verde.

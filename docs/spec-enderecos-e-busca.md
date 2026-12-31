# Endereços e busca na web — Especificação (RF-25 e RF-18)

Complementa a [especificação técnica](especificacao-tecnica.md).

## Objetivo

Ao digitar um endereço, o Spot o abre direto no navegador padrão. Ao digitar qualquer outra coisa, a busca na web continua disponível.

## Fora de escopo

- Sugestões de busca ou de sites enquanto se digita.
- Ler o histórico ou os favoritos do navegador.
- Verificar se o endereço existe (nenhuma consulta DNS ou HTTP).
- Abrir outros esquemas digitados (`file:`, `javascript:`, `ms-settings:`, `mailto:`).

## Comportamento

| Situação | Primeiro item de web | Enter | Ctrl+Enter |
| --- | --- | --- | --- |
| É endereço | "Abrir youtube.com" | abre o endereço | busca o texto na web |
| Não é endereço | "Buscar na web: texto" | busca na web | — |

- Quando o texto é um endereço, "Buscar na web" continua como último item da lista (RF-18).
- Ctrl+C sobre o item copia a URL completa.
- O subtítulo do item mostra a URL que será aberta, já com o esquema.
- Texto com prefixo (`>`, `cmd>`, `wsl>`, `cb `) não passa por este provedor.

## Regras de detecção

Aplicadas em ordem ao texto sem espaços nas pontas. A primeira que decidir encerra.

1. Vazio: nenhum resultado.
2. Contém espaço ou `\`: busca.
3. Começa com `http://` ou `https://` (sem diferenciar maiúsculas): endereço se `Uri.TryCreate` aceitar, houver host e não houver usuário (`usuario@`); senão, busca.
4. Separa o host e a porta do resto no primeiro `/`, `?` ou `#`. Se essa primeira parte tiver `@`: busca.
5. Porta presente e fora de 1–65535, ou não numérica: busca.
6. Host `localhost`, IPv6 entre colchetes, ou IPv4 com exatamente quatro octetos de 0 a 255: endereço. Não usar só `IPAddress.TryParse`, que aceita `10.5`.
7. Domínio: endereço se tiver pelo menos dois rótulos, cada um com 1 a 63 caracteres (letras, números e hífen, sem hífen nas pontas), até 253 no total, e o último estiver na lista de TLDs. Acentos são convertidos com `IdnMapping` antes da conferência.
8. Todo o resto: busca.

Nomes de um rótulo só, como `intranet`, viram busca. Para abri-los, digitar `http://intranet`.

**Lista de TLDs:** arquivo [`tlds-alpha-by-domain.txt`](https://data.iana.org/TLD/tlds-alpha-by-domain.txt) da IANA, embarcado no pacote e atualizado a cada versão.

## Montagem da URL

- Com esquema digitado: usa o texto como está.
- `localhost` ou IP sem esquema: acrescenta `http://`.
- Domínio sem esquema: acrescenta `https://`.
- Caminho e consulta mantêm maiúsculas e minúsculas.

## Posição na lista

- Com `http://`, `https://` ou `www.`: o endereço é o Melhor resultado.
- Se um app ou arquivo tiver nome igual ao texto (`notas.md`, `backup.zip`): o app ou arquivo fica em primeiro e o endereço em segundo.
- Nos demais casos: o endereço é o Melhor resultado.

Quem decide é o motor de busca, que vê os resultados de todos os provedores. Um arquivo que chegue depois não muda o item que o usuário já selecionou.

## Implementação

- `AddressDetector` (`Spot.Core`) decide e monta a URL, sem consultar a rede.
- `WebSearchProvider` devolve o item de endereço (`Address`, `SecondaryTarget`) e o de busca.
- `SearchEngine` posiciona o endereço na lista.
- `ActionExecutor` abre `SecondaryTarget` no Ctrl+Enter.
- O endereço aberto entra no histórico de uso, como os demais itens.

## Configuração

| Chave | Padrão | Regra |
| --- | --- | --- |
| `web.searchUrl` | `https://www.bing.com/search?q={texto}` | Deve começar com `https://` e conter `{texto}`; se for inválida, vale o padrão |

`{texto}` é substituído por `Uri.EscapeDataString(texto)`.

## Casos de teste

| Entrada | Resultado |
| --- | --- |
| `youtube.com` | `https://youtube.com/` |
| `WWW.YouTube.com` | `https://www.youtube.com/` |
| `github.com/LucasFelip` | `https://github.com/LucasFelip` |
| `lsdi.ufma.br` | `https://lsdi.ufma.br/` |
| `http://intranet` | `http://intranet/` |
| `localhost:4200` | `http://localhost:4200/` |
| `192.168.0.1` | `http://192.168.0.1/` |
| `[::1]:8080` | `http://[::1]:8080/` |
| `notas.md` | `https://notas.md/` (a posição depende de existir o arquivo) |
| `intranet` | busca |
| `como fazer café` | busca |
| `3.14` | busca |
| `10.5` | busca |
| `1.5/2` | busca |
| `999.1.1.1` | busca |
| `localhost:99999` | busca |
| `fulano@exemplo.com` | busca |
| `C:\temp\a.com` | busca |
| `javascript:alert(1)` | busca |
| `relatorio.docx` | busca |

## Critérios de aceite

1. Todos os casos de teste passam como testes unitários.
2. Enter em `youtube.com` abre o site no navegador padrão do Windows, e a janela do Spot fecha.
3. Ctrl+Enter no mesmo item busca "youtube.com" na web.
4. A detecção não gera tráfego de rede.
5. Trocar `web.searchUrl` muda o buscador usado.

# Handoff: Impressora SPX

## Estado do repositório

- Branch: `ccr-6450a19a-8gz32b` (continua `ccr-eb1602ff-q9y9ai`).

## O que existe

- `ImpressoraSPX/`
  - `Impressora SPX.cmd` e `iniciar.ps1`: originais do usuário, sem alteração.
  - `LEIA-ME.md`: manual de uso, com a seção de ajustes do `config.json`.
  - `src/`: arquivos C# (ver tabela abaixo).
- O zip de entrega (`ImpressoraSPX.zip`) é gerado a partir da pasta e ignorado pelo git.

| Arquivo | Função |
|---|---|
| `Base.cs` | Pastas, log, JSON, config, estado compartilhado |
| `Respostas.cs` | Lê `respostas.json` (o que responder a cada endereço do SPX) |
| `Servidor.cs` | Servidor HTTP/HTTPS na porta 21317 |
| `Rotas.cs` | Trata os pedidos do SPX, grava a pasta `conversa\`, lê multipart/JSON/base64 |
| `Fila.cs` | Fila persistente em `fila\` e monitor da impressora |
| `Pdf.cs` | Converte o PDF em imagem pelo leitor do Windows (`Windows.Data.Pdf`) |
| `Impressora.cs` | Spooler do Windows: lista impressoras, lê status, imprime, etiqueta de teste |
| `Https.cs` | Certificado próprio e confiança só para o usuário atual |
| `Janela.cs` | Janela e ícone perto do relógio |
| `Programa.cs` | Ponto de entrada chamado pelo `iniciar.ps1` |
| `Comandos.cs` | Imagem da etiqueta → comandos PPLB (EPL) ou PPLZ (ZPL) |
| `Direto.cs` | Envio sem driver: porta USB direta (usbprint) e fila do Windows em modo RAW |

## Testes feitos

- Compilação com Mono em modo C# 5 (versão que o `iniciar.ps1` usa no Windows): OK.
- No Linux, com curl:
  - Pedido igual ao do print do SPX (multipart, `width=70`, `height=40`) respondido com `{"retcode":0}`, por HTTP e HTTPS com o nome `printproxy.wms.shopeemobile.com`.
  - Chunked, JSON base64 e keep-alive: OK.
  - Página de status no navegador: OK.
  - Etiqueta de teste 70×40 renderizada corretamente.
- **Não testado:** tudo que depende do Windows. Leitura de PDF, impressão na Elgin, janela, criação de certificado e atalho de inicialização.

## Mudança: impressão sem driver da Elgin

O computador de uso **não tem driver da Elgin**. O caminho antigo (desenhar a imagem pelo driver com `PrintDocument`)
não serve lá. Agora:

- `Comandos.cs`: transforma a imagem da etiqueta (1 bit) em comandos da impressora.
  - PPLB/EPL (padrão): `N`, `q<largura>`, `Q<altura>,<espaço>`, `GW0,0,<bytes/linha>,<altura>,<binário invertido>`, `P<cópias>`.
    No `GW` o bit 0 é ponto preto, por isso os bits vão invertidos.
  - PPLZ/ZPL: `^XA^PW^LL^FO0,0^GFA,...^FS^PQ<cópias>^XZ` (bit 1 = preto, em hexadecimal).
  - A L42 Pro reconhece a linguagem sozinha (fichas técnicas: "EPL/ZPL/PPLA/PPLB com reconhecimento automático").
    ZPL pode depender de firmware, por isso o padrão é PPLB.
- `Direto.cs`:
  - `UsbDireto`: acha a impressora pela interface `GUID_DEVINTERFACE_USBPRINT` (usbprint.sys, já vem no Windows),
    lê o ID IEEE 1284 (modelo) e o byte de estado (0x20 = sem papel), e escreve os bytes com `WriteFile`
    sobreposto e limite de 60 s. Não precisa de fila do Windows, driver nem administrador.
  - `Impressora.ImprimirBruto`: os mesmos bytes por uma fila do Windows em modo RAW (serve com qualquer driver).
- `Fila.cs`: a lista de impressoras traz primeiro as **USB direto: ...** e depois as filas do Windows em porta USB.
  Cópia dos bytes enviados em `etiquetas\ultima-pplb.prn` / `ultima-pplz.prn`.
  Corrigido de passagem: com rotação 90/270 e PDF sem tamanho, largura e altura eram trocadas duas vezes.
- `Janela.cs`: lista "Linguagem" (PPLB, PPLZ, Imagem pelo driver) ao lado do botão Sair.
- `config.json`: novos `Linguagem`, `EspacoMm` (padrão 3), `LerEstadoUsb` (padrão true).

Testado aqui (Linux/Mono, C# 5): compila; etiqueta de teste gerada em PPLB e PPLZ e decodificada de volta para imagem,
igual à original. **Não testado:** a parte Windows (SetupAPI, usbprint, WritePrinter) e a impressora de verdade.

## Próximos passos

1. No computador de uso, abrir o programa com a Elgin ligada. A janela deve mostrar **USB direto: ...**.
   - Se mostrar "Nenhuma impressora USB encontrada": ver no Gerenciador de Dispositivos se existe
     "Suporte para impressão USB". Sem ele o Windows não reconhece a impressora como impressora.
2. "Imprimir teste" em PPLB. Se não sair, trocar para PPLZ e testar de novo.
3. Se sair em branco ou pular etiquetas: ajustar `EspacoMm`, ou `-1` para usar o que está guardado na impressora.
4. Depois, testar uma etiqueta real do SPX (70x40 e 100x150).
5. Se "Sem papel" aparecer com papel no lugar, `LerEstadoUsb: false`.
6. Possível falta: PPLA (protocolo Datamax) não foi implementado; só se PPLB e PPLZ não funcionarem.

## Arquivos para diagnóstico

Todos ficam em `%LOCALAPPDATA%\ImpressoraSPX` (botão "Abrir pasta de registros" na janela):

- `log.txt`: diário do programa. Procurar "Impressora no USB:" (modelo e ID 1284), "Estado da porta USB:" e "Enviada para ...".
- `etiquetas\ultima-pplb.prn` / `ultima-pplz.prn`: os bytes exatos que foram para a impressora.
- `erro.txt`: aparece quando o programa não abre. Mostra o motivo.
- `conversa\<data>\`: cada pedido do SPX, com cabeçalhos, campos e a resposta dada.
- `fila\`: etiquetas esperando para sair.
- `respostas.json` e `config.json`: ajustes do programa.

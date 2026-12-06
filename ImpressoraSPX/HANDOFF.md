# Handoff: Impressora SPX

## Estado do repositório

- Branch: `ccr-eb1602ff-q9y9ai`
- Último commit: `048f97a` (correção CS0012 em `src/Pdf.cs`)
- Árvore limpa e sincronizada com o remoto no momento deste handoff.
- Obs.: um `git diff` mostrou nenhuma mudança pendente, mas vale conferir antes de seguir.

## O que existe

- `ImpressoraSPX/`
  - `Impressora SPX.cmd` e `iniciar.ps1`: originais do usuário, sem alteração.
  - `LEIA-ME.md`: manual de uso, com a seção de ajustes do `config.json`.
  - `src/`: 13 arquivos C# reconstruídos (ver tabela abaixo).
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

## Testes feitos

- Compilação com Mono em modo C# 5 (versão que o `iniciar.ps1` usa no Windows): OK.
- No Linux, com curl:
  - Pedido igual ao do print do SPX (multipart, `width=70`, `height=40`) respondido com `{"retcode":0}`, por HTTP e HTTPS com o nome `printproxy.wms.shopeemobile.com`.
  - Chunked, JSON base64 e keep-alive: OK.
  - Página de status no navegador: OK.
  - Etiqueta de teste 70×40 renderizada corretamente.
- **Não testado:** tudo que depende do Windows. Leitura de PDF, impressão na Elgin, janela, criação de certificado e atalho de inicialização.

## Problema atual

- O programa mostra "Imprimindo" e depois "Pronta", ou seja, o Windows dá a impressão como concluída.
- **A página de teste do próprio Windows também não sai.** Logo, o problema é hardware, cabo, porta USB, driver ou alimentação, e não o código.

## Próximos passos

1. Resolver a impressora, pelo que está na ordem:
   - Papel e ribbon instalados e passando, tampa fechada.
   - Teste pelo botão FEED da própria impressora (etiqueta de configuração). Anotar o modo de linguagem (PPLA, PPLB ou PPLZ).
   - Trocar porta e cabo USB. Conferir no Gerenciador de Dispositivos se há erro.
   - Conferir a porta marcada em Propriedades → Portas da impressora Elgin.
   - Reinstalar o driver oficial da Elgin L42 Pro, se necessário.
2. Quando a página de teste do Windows sair, testar "Imprimir teste" do programa.
3. Depois, testar uma etiqueta real do SPX.
4. Se o teste do programa sair em branco com a impressora funcionando, suspeitar, nesta ordem:
   - Tamanho personalizado 70×40 não aceito pelo driver.
   - Driver em modo de comandos, e não de imagem.

## Arquivos para diagnóstico

Todos ficam em `%LOCALAPPDATA%\ImpressoraSPX` (botão "Abrir pasta de registros" na janela):

- `log.txt`: diário do programa. Procurar "Enviada para ..." depois de "Etiqueta de teste pedida".
- `erro.txt`: aparece quando o programa não abre. Mostra o motivo.
- `conversa\<data>\`: cada pedido do SPX, com cabeçalhos, campos e a resposta dada.
- `fila\`: etiquetas esperando para sair.
- `respostas.json` e `config.json`: ajustes do programa.

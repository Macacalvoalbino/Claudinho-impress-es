# Impressora SPX

Este programa recebe as etiquetas do SPX e imprime na impressora Elgin ligada no cabo USB.
Ele faz o trabalho que o Turtle fazia. Não precisa de senha de administrador e não instala nada.

## Como abrir

1. Copie a pasta inteira do programa para o computador (pode ser a Área de Trabalho ou qualquer outra pasta).
   Copie a pasta toda. Se faltar arquivo, o programa não abre.
2. Ligue a impressora Elgin no cabo USB e deixe ligada.
3. Dê dois cliques em **Impressora SPX.cmd**.
4. Na primeira vez demora alguns segundos (o programa se prepara). Depois abre mais rápido.
   Pode aparecer uma janela preta por um instante. É normal.
5. A janela **Impressora SPX** abre e aparece um círculo colorido perto do relógio do Windows.

Só pode haver um programa aberto por vez. Se você abrir de novo, a janela que já existe aparece.

Se o Turtle estiver aberto neste computador, o programa avisa que a porta 21317 está em uso.
Feche o Turtle e abra a Impressora SPX de novo.

## Não precisa de driver da Elgin

O programa **não usa o driver da Elgin**. Ele monta os comandos da própria impressora e manda direto pelo cabo USB,
pelo "Suporte para impressão USB" que já vem no Windows. Não instala nada e não pede administrador.

- Na janela, a impressora aparece como **USB direto: ...** (o nome que a própria impressora informa).
- A linguagem dos comandos fica na lista ao lado do botão **Sair**:
  - **PPLB (EPL)**: o padrão. Funciona na L42 Pro sem mexer em nada.
  - **PPLZ (ZPL)**: use se o teste não sair em PPLB.
  - **Imagem pelo driver**: só para um computador que tenha o driver da Elgin instalado.
- A etiqueta de teste mostra qual linguagem foi usada (ex.: *Etiqueta de teste 70 x 40 mm · PPLB*).
- Se no computador existir uma impressora do Windows instalada na porta USB (qualquer driver, até "Genérico / Somente texto"),
  ela também aparece na lista. O programa manda para ela os mesmos comandos, sem o driver desenhar nada.

### Se aparecer "Nenhuma impressora USB encontrada"

1. Confira se a impressora está ligada e o cabo USB encaixado dos dois lados. Troque de porta USB.
2. Abra o **Gerenciador de Dispositivos** (Windows + X). Com a impressora ligada deve aparecer
   **Suporte para impressão USB** (em "Controladores USB" ou "Impressoras"). É por ele que o programa fala com a impressora.
3. Se ela aparecer só em "Outros dispositivos" com um sinal amarelo, o Windows não reconheceu o aparelho como impressora.
   Leve o `log.txt` para quem monta o programa.

### Se o teste não sair

1. Aperte o botão FEED da impressora: tem que avançar uma etiqueta. Se não avança, o problema é papel, ribbon ou tampa.
2. Troque a linguagem para **PPLZ (ZPL)** e clique em **Imprimir teste** de novo.
3. Se sair uma etiqueta em branco ou várias etiquetas avançando: troque a linguagem, ou ajuste `EspacoMm` (veja o fim deste manual).
4. Leve para quem monta o programa: `log.txt` e os arquivos `etiquetas\ultima-pplb.prn` / `ultima-pplz.prn`
   (são exatamente os bytes que foram para a impressora).

## O que as cores querem dizer

A cor aparece na janela e no círculo perto do relógio. Uma diferença: com **Desconectada** e nenhuma etiqueta esperando, o texto da janela fica vermelho, mas o círculo perto do relógio fica cinza.

| Cor | O que está escrito | O que significa |
|---|---|---|
| Verde | **Pronta** | Está tudo certo. Pode imprimir. |
| Azul | **Imprimindo** | Uma etiqueta está saindo. |
| Vermelho | **Sem papel**, **Tampa aberta**, **Pausada**, **Erro** | A impressora não consegue imprimir. |
| Vermelho | **Desconectada** | O cabo está solto ou a impressora está desligada. |
| Cinza | **Sem informação** | A impressora não respondeu sobre o estado dela. |
| Cinza | **Procurando a impressora...** | O programa acabou de abrir e ainda está procurando a impressora. Espere alguns segundos. |

Abaixo do estado a janela mostra o modelo da impressora.
Se estiver escrito **Nenhuma impressora USB encontrada**, confira o cabo USB e se a impressora está ligada.

## O que fazer quando acabar o papel (ou outro problema)

Quando a impressora não pode imprimir, **as etiquetas não se perdem**. Elas ficam guardadas e esperam.

Quando isso acontece:

- a janela vem para a frente e **fica toda vermelha**;
- aparece em letras grandes, por exemplo, **3 etiquetas esperando: sem papel**;
- a lista mostra a hora em que cada etiqueta chegou e o tamanho;
- sai um aviso perto do relógio, na hora e de novo a cada 30 segundos, até a fila andar.

O que fazer:

1. Resolva o problema: ponha papel, feche a tampa, ligue a impressora, confira o cabo.
2. Quando a impressora ficar pronta, as etiquetas saem sozinhas, na mesma ordem em que chegaram. Não precisa clicar em nada.
3. Só use o botão **Descartar fila** se você não quer mais essas etiquetas (por exemplo, se vai imprimir de novo pelo SPX).
   O programa pergunta antes. Depois de descartar, elas não voltam.

## Os botões da janela

- **Imprimir teste**: imprime uma etiqueta de teste pequena (70 x 40), que cabe nas duas bobinas. Use para ver se a impressora e o programa estão bem.
- **Reimprimir última**: imprime de novo o último pedido do SPX que saiu (a etiqueta de teste não conta). Se ainda não saiu nenhum, o programa avisa.
- **Abrir pasta de registros**: abre a pasta com os registros (veja mais abaixo).
- **Abrir junto com o Windows**: marque se quer que o programa abra sozinho quando o computador ligar.
- **Sair**: fecha o programa de verdade. Se houver etiquetas esperando, elas ficam guardadas e saem quando você abrir de novo.
- Se houver mais de uma impressora USB, aparece uma lista para escolher qual usar. A escolha fica guardada.

A janela também mostra se o SPX já falou com o programa (**SPX conectado às ...**), a miniatura da última etiqueta e quantas etiquetas saíram hoje.

**Fechar a janela no X não fecha o programa.** Ele continua trabalhando perto do relógio.
Para ver a janela de novo, dê dois cliques no círculo colorido. Para fechar de vez, use o botão **Sair**.

## Avisos amarelos na janela

Às vezes aparece uma faixa amarela com um aviso:

- **O SPX tentou uma conexão segura (HTTPS)**: o SPX só conversa por HTTPS. Veja "Ativar HTTPS" mais abaixo.
- **O SPX pediu algo novo: ...**: o SPX pediu um endereço que o programa ainda não conhecia. O programa respondeu "tudo bem" e guardou o pedido. Guarde esta informação para quem monta o programa.
- **O arquivo respostas.json tem um erro: ...**: veja "Como corrigir o respostas.json" mais abaixo.

## Primeira ida ao desktop de teste

Roteiro para a primeira vez, no computador de teste:

1. Copie a pasta e abra **Impressora SPX.cmd**. Ligue a Elgin no USB.
   A janela deve mostrar **Pronta** em verde e o modelo da impressora.
2. Clique em **Imprimir teste**. Uma etiqueta deve sair.
3. Abra o SPX no Chrome e imprima uma etiqueta pequena (70 x 40) e uma grande (100 x 150).
   Se o Chrome perguntar se o site pode acessar aparelhos ou apps da rede local (ou "deste dispositivo"), clique em **Permitir**.
   Se depois de imprimir pelo SPX a pasta `conversa` continuar vazia, clique no cadeado da barra de endereço do Chrome e confira se o acesso à rede local está permitido para o site.
4. Se o SPX reclamar ou não imprimir: copie a pasta `conversa` do dia (veja "Onde ficam os registros") e traga para quem monta o programa.
   Com ela dá para ajustar o `respostas.json`.
5. Se quiser ajudar mais, no Chrome aperte F12, abra **Sources** e procure (Ctrl+Shift+F) por `21317` no código do SPX.
   Isso mostra quais endereços e respostas o SPX espera.

### Ativar HTTPS (só se precisar)

Se a janela mostrar **O SPX tentou uma conexão segura (HTTPS)**:

1. Clique em **Ativar HTTPS**.
2. O Windows abre uma janela perguntando se você confia no certificado. Escolha **Sim**. Não pede senha de administrador.
3. A janela avisa: **Feche e abra a Impressora SPX de novo**. Clique em **Sair** e abra pelo **Impressora SPX.cmd**.

Se o botão não funcionar, dá para fazer pela linha de comando. Abra o PowerShell na pasta do programa e rode, um de cada vez:

```
powershell -NoProfile -ExecutionPolicy Bypass -Mta -File iniciar.ps1 --https-criar
powershell -NoProfile -ExecutionPolicy Bypass -Mta -File iniciar.ps1 --https-confiar
```

Depois feche e abra a Impressora SPX de novo. Para desfazer o HTTPS, rode o mesmo comando com `--https-remover`.

## Onde ficam os registros

Tudo fica na pasta `%LOCALAPPDATA%\ImpressoraSPX`. O jeito mais fácil de chegar lá é o botão **Abrir pasta de registros**.
Outro jeito: aperte as teclas Windows + R, escreva `%LOCALAPPDATA%\ImpressoraSPX` e aperte Enter.

- `log.txt`: o diário do programa (abriu, o SPX conversou, imprimiu, deu problema).
- `conversa\` (uma pasta por dia): cada pedido que o SPX fez, com a resposta que o programa deu. Os PDFs ficam ao lado.
  Esta é a pasta que se leva para quem monta o programa quando algo não funciona.
- `fila\`: as etiquetas que estão esperando para sair. Os arquivos somem quando as etiquetas saem.
- `etiquetas\`: o PDF e a imagem da última etiqueta.
- `erro.txt`: aparece só quando o programa não consegue abrir. Ele diz o que deu errado.
- `respostas.json` e `config.json`: ajustes do programa.

O programa guarda `conversa\` e `etiquetas\` por 7 dias e apaga os mais velhos sozinho (ao abrir e a cada virada do dia).

## Como corrigir o respostas.json

O arquivo `respostas.json` (na pasta de registros) diz ao SPX o que responder.
Se alguém mexer e errar, o programa **continua funcionando com as respostas de antes** e a janela mostra o aviso **O arquivo respostas.json tem um erro: ...**.

Para corrigir:

1. Clique em **Abrir pasta de registros** e abra o `respostas.json` no Bloco de Notas.
2. Corrija o erro que o aviso descreve (uma vírgula faltando, aspas fora do lugar, etc.).
3. Salve. Não precisa fechar o programa: ele lê o arquivo de novo sozinho.
4. Quando o aviso sumir da janela, está certo.

Se não conseguir arrumar, apague o `respostas.json` da pasta de registros e feche e abra o programa: ele cria um novo, com as respostas originais.

## Como desfazer (tirar o programa do computador)

1. Clique em **Sair** na janela.
2. Desmarque **Abrir junto com o Windows** antes de sair, ou apague o atalho: aperte Windows + R, escreva `shell:startup` e apague o atalho **Impressora SPX** que estiver lá.
3. Apague a pasta de registros: Windows + R, escreva `%LOCALAPPDATA%\ImpressoraSPX` e apague a pasta inteira.
   Atenção: se houver etiquetas esperando em `fila\`, elas se perdem.
4. Apague a pasta do programa que você copiou.

Se você usou **Ativar HTTPS**, rode antes `iniciar.ps1 --https-remover` (veja acima) para tirar o certificado do Windows.
Nada mais foi mexido no computador. Nada foi instalado. Na Elgin, só o tamanho da etiqueta (largura, altura e espaço, que vão junto com cada etiqueta em PPLB) pode ficar guardado nela.

## Ajustes finos no config.json

Ficam na pasta de registros. Salve o arquivo e use **Sair** e abra de novo para valer.

| Ajuste | Para que serve |
|---|---|
| `Rotacao` | Se a etiqueta sair girada: `0`, `90`, `180` ou `270`. |
| `Linguagem` | `PPLB` (padrão), `PPLZ` ou `IMAGEM` (só com driver da Elgin). O mesmo que a lista da janela. |
| `EspacoMm` | Espaço entre uma etiqueta e outra no rolo, em mm (padrão `3`). Saem etiquetas a mais ou a imagem "anda": ajuste. `-1` usa o que está guardado na impressora. Vale para PPLB. |
| `LerEstadoUsb` | `true` (padrão): mostra **Sem papel** quando a impressora avisa pelo cabo. Se aparecer "Sem papel" com papel no lugar, ponha `false`. |
| `Limiar` | Deixa tudo preto e branco para o código de barras sair nítido (padrão `160`). Saiu fraco: aumente (ex.: `190`). Saiu borrado ou grosso: diminua (ex.: `130`). Sem driver é sempre preto e branco (`0` vira `160`). |
| `DeslocarXmm`, `DeslocarYmm` | Empurra a etiqueta para a direita/baixo (valores negativos: esquerda/cima), em milímetros. |
| `Dpi` | `0` = 203, o da Elgin L42 Pro (no modo `IMAGEM`, pergunta ao driver). |
| `Impressora` | A impressora escolhida (o programa preenche sozinho). |

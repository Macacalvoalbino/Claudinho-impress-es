# Claudinho-impress-es
Soluções de impressão

## Monitor de impressão SPX

Ferramenta para Windows que **monitora todo o processo de impressão** e descobre
**qual programa o SPX usa para mandar as etiquetas para a impressora**.
Não precisa instalar nada: é só um script PowerShell.

### Como usar

1. Copie a pasta (ou pelo menos `monitor-impressao-spx.ps1` e `INICIAR-MONITOR.bat`)
   para o computador onde o SPX imprime.
2. Dê dois cliques em **`INICIAR-MONITOR.bat`** e aceite o pedido de Administrador.
3. Espere aparecer `MONITORANDO...`.
4. Vá no SPX e **imprima 2 ou 3 etiquetas** normalmente.
5. Volte na janela do monitor e aperte **Q**.
6. Uma pasta abre na Área de Trabalho em `monitor-spx\<data-hora>\` com o **`RESUMO.txt`**.

Se as etiquetas saem rápido demais e o resumo não mostrar nenhum arquivo de spool,
use **`INICIAR-MONITOR-MANTER-JOBS.bat`**: ele liga temporariamente
"Manter documentos impressos" nas impressoras (e desliga sozinho ao sair).

### O que é monitorado

| Camada | O que mostra |
|---|---|
| Processos | Todo programa que abre/fecha, com caminho, linha de comando e processo pai |
| Conexões locais (127.0.0.1) | Página web (SPX) → agente de impressão instalado no PC (Lodop, QZ Tray, Zebra Browser Print, JSPrintManager...) |
| Conexões de rede 9100/515/631 | Programa mandando direto para impressora de rede |
| Fila do Windows | Nome do documento, dono, impressora, tipo de dados |
| Spool (`spool\PRINTERS`) | Copia cada arquivo e identifica o formato: **ZPL / TSPL / EPL** (comando RAW de impressora térmica) ou **EMF / XPS** (impressão comum) |
| Log PrintService | Eventos do serviço de impressão (o script liga esse log) |
| Momento da impressão | Janela em primeiro plano e programas com `winspool.drv` carregado |

A cada impressão o monitor cruza tudo isso e dá pontos aos suspeitos. No fim, o
`RESUMO.txt` traz o **ranking** com o motivo de cada pontuação.

### Como ler o resultado

- **1º lugar recebeu "conexão local na porta X"** → o SPX (no navegador) entrega a
  etiqueta a esse programa, e é *ele* que imprime. Esse é o programa de impressão.
- **Spool em ZPL/TSPL/EPL** → a etiqueta vai como comando direto para a impressora
  térmica (típico de agentes de impressão ou de um aplicativo próprio do SPX).
- **Spool em EMF/XPS e 1º lugar é `chrome.exe`/`msedge.exe`** → quem imprime é o próprio
  navegador (diálogo de impressão ou modo `--kiosk-printing`); não há programa extra.
- **`splwow64.exe`** → um programa de 32 bits imprimindo em Windows 64 bits; veja quem o abriu.

### Arquivos gerados

- `RESUMO.txt` – conclusão e ranking de suspeitos
- `log.txt` – tudo que aconteceu, em ordem
- `eventos.csv` – o mesmo log para abrir no Excel (separador `;`)
- `snapshot-inicial.txt` – impressoras, portas, programas escutando portas locais,
  serviços, programas instalados e inicialização automática relacionados a impressão
- `spool-copiado\` – cópia dos arquivos que foram para a impressora

### Opções (linha de comando)

```powershell
.\monitor-impressao-spx.ps1 [-IntervaloMs 500] [-JanelaSegundos 15] [-DuracaoMinutos 0]
                            [-ManterJobs] [-Impressora "Nome exato"] [-PastaSaida C:\saida] [-SemElevar]
```

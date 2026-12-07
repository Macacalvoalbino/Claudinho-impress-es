#Requires -Version 5.1
<#
.SYNOPSIS
    Monitora todo o processo de impressao do Windows para descobrir qual
    programa o SPX usa para mandar as etiquetas para a impressora.

.DESCRIPTION
    Observa, ao mesmo tempo, todas as camadas por onde uma impressao passa:

      1. Processos que abrem/fecham (com linha de comando e processo pai)
      2. Conexoes locais (127.0.0.1) - e assim que paginas web (como o SPX)
         falam com "agentes de impressao" instalados no PC (Lodop, QZ Tray,
         Zebra Browser Print, JSPrintManager, etc.)
      3. Conexoes diretas com impressoras de rede (portas 9100/515/631)
      4. Fila de impressao do Windows (Win32_PrintJob)
      5. Arquivos de spool (C:\Windows\System32\spool\PRINTERS) - copia cada
         arquivo e identifica o formato (ZPL, TSPL, EPL, EMF, XPS, PDF...)
      6. Log do servico de impressao (Microsoft-Windows-PrintService/Operational)
      7. Janela em primeiro plano e processos com winspool.drv carregado
         no momento de cada impressao

    A cada impressao detectada ele cruza essas informacoes e da pontos aos
    programas suspeitos. Ao sair (tecla Q ou Ctrl+C) gera um RESUMO com o
    programa mais provavel.

.PARAMETER IntervaloMs
    Intervalo entre as verificacoes, em milissegundos. Padrao: 500.

.PARAMETER PastaSaida
    Onde salvar os relatorios. Padrao: Area de Trabalho\monitor-spx

.PARAMETER JanelaSegundos
    Quantos segundos antes de uma impressao sao considerados na correlacao.
    Padrao: 15.

.PARAMETER DuracaoMinutos
    Para sozinho depois de X minutos. 0 = so para com Q / Ctrl+C.

.PARAMETER ManterJobs
    Liga temporariamente "Manter documentos impressos" nas impressoras, para
    que os trabalhos nao sumam rapido demais da fila. Desliga ao sair.

.PARAMETER Impressora
    Usado com -ManterJobs: aplica so nessa impressora (nome exato).

.PARAMETER SemElevar
    Nao tenta reabrir como Administrador (algumas informacoes ficam faltando).

.EXAMPLE
    .\monitor-impressao-spx.ps1

.EXAMPLE
    .\monitor-impressao-spx.ps1 -ManterJobs -Impressora "ZDesigner GC420t (EPL)"
#>
[CmdletBinding()]
param(
    [int]$IntervaloMs = 500,
    [string]$PastaSaida = (Join-Path ([Environment]::GetFolderPath('Desktop')) 'monitor-spx'),
    [int]$JanelaSegundos = 15,
    [int]$DuracaoMinutos = 0,
    [switch]$ManterJobs,
    [string]$Impressora = '',
    [switch]$SemElevar
)

Set-StrictMode -Off
$ErrorActionPreference = 'SilentlyContinue'

# ---------------------------------------------------------------------------
# Elevacao (Administrador e necessario para ler o spool e os modulos de
# processos de outros usuarios)
# ---------------------------------------------------------------------------
$identidade = [Security.Principal.WindowsIdentity]::GetCurrent()
$ehAdmin = ([Security.Principal.WindowsPrincipal]$identidade).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $ehAdmin -and -not $SemElevar) {
    $argumentos = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-NoExit', '-File', "`"$PSCommandPath`"")
    foreach ($chave in $PSBoundParameters.Keys) {
        $valor = $PSBoundParameters[$chave]
        if ($valor -is [System.Management.Automation.SwitchParameter]) {
            if ($valor.IsPresent) { $argumentos += "-$chave" }
        } else {
            $argumentos += "-$chave"
            $argumentos += "`"$valor`""
        }
    }
    try {
        Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argumentos -ErrorAction Stop
        exit
    } catch {
        Write-Warning 'Nao foi possivel abrir como Administrador. Continuando com permissoes limitadas.'
    }
}

# ---------------------------------------------------------------------------
# Configuracao
# ---------------------------------------------------------------------------
$PALAVRAS = @('spx', 'shopee', 'print', 'lodop', 'qz', 'label', 'etiqueta', 'zebra', 'zdesigner',
              'elgin', 'argox', 'tsc', 'bematech', 'zpl', 'impress', 'browserprint',
              'jsprintmanager', 'webclientprint', 'printnode', 'kiosk')
$rxPalavras = '(?i)(' + (($PALAVRAS | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')'

# Agentes de impressao conhecidos que sites usam para imprimir sem dialogo
$AGENTES = @(
    @{ Nome = 'C-Lodop / Lodop (muito usado por sistemas chineses)'; Portas = @(8000, 18000, 8443);        Rx = '(?i)c?lodop' },
    @{ Nome = 'Zebra Browser Print';                               Portas = @(9100, 9101);               Rx = '(?i)browserprint|browser print' },
    @{ Nome = 'QZ Tray';                                           Portas = @(8181, 8182, 8282, 8283, 8383, 8384, 8484, 8485); Rx = '(?i)qz[- ]?tray' },
    @{ Nome = 'JSPrintManager (Neodynamic)';                       Portas = @();                         Rx = '(?i)jsprintmanager|jspm' },
    @{ Nome = 'WebClientPrint (Neodynamic)';                       Portas = @();                         Rx = '(?i)webclientprint|wcpp' },
    @{ Nome = 'PrintNode';                                         Portas = @();                         Rx = '(?i)printnode' }
)

# Processos que o proprio monitor dispara ou que sao ruido constante
$IGNORAR_NOVOS = '(?i)^(tasklist|wevtutil|wmiprvse|conhost|rundll32|backgroundtaskhost|runtimebroker|searchprotocolhost|searchfilterhost|dllhost|smartscreen|audiodg|svchost)\.exe$'
$IGNORAR_WINSPOOL = '(?i)^(spoolsv|explorer|powershell|powershell_ise|pwsh|printisolationhost|svchost|searchapp|searchhost|shellexperiencehost|startmenuexperiencehost|textinputhost|sihost|ctfmon)\.exe$'

$PORTAS_IMPRESSORA_REDE = @(9100, 515, 631)
$LOG_PRINTSERVICE = 'Microsoft-Windows-PrintService/Operational'

# ---------------------------------------------------------------------------
# Pastas de saida
# ---------------------------------------------------------------------------
$sessao = Join-Path $PastaSaida (Get-Date -Format 'yyyyMMdd-HHmmss')
$pastaSpool = Join-Path $sessao 'spool-copiado'
New-Item -ItemType Directory -Force -Path $pastaSpool | Out-Null
$arqLog = Join-Path $sessao 'log.txt'
$arqSnapshot = Join-Path $sessao 'snapshot-inicial.txt'
$arqResumo = Join-Path $sessao 'RESUMO.txt'
$arqCsv = Join-Path $sessao 'eventos.csv'
$utf8 = New-Object System.Text.UTF8Encoding($true)

$script:eventos = New-Object System.Collections.Generic.List[object]
$script:correlacoes = New-Object System.Collections.Generic.List[object]
$script:pontos = @{}          # exe -> pontuacao
$script:motivos = @{}         # exe -> lista de motivos
$script:formatos = @{}        # formato -> quantidade
$script:recentesProc = New-Object System.Collections.Generic.List[object]
$script:recentesConn = New-Object System.Collections.Generic.List[object]
$script:ultimaCorrelacao = [datetime]::MinValue
$script:totalJobs = 0
$script:impressorasAlteradas = @()

# ---------------------------------------------------------------------------
# Utilitarios
# ---------------------------------------------------------------------------
function Write-Log {
    param([string]$Tipo, [string]$Mensagem, [ConsoleColor]$Cor = 'Gray')
    $hora = Get-Date -Format 'HH:mm:ss.fff'
    $linha = '[{0}] {1,-18} {2}' -f $hora, $Tipo, $Mensagem
    Write-Host $linha -ForegroundColor $Cor
    [IO.File]::AppendAllText($arqLog, $linha + [Environment]::NewLine, $utf8)
    $script:eventos.Add([pscustomobject]@{ Hora = $hora; Tipo = $Tipo; Mensagem = $Mensagem })
}

function Write-Snapshot {
    param([string]$Texto)
    [IO.File]::AppendAllText($arqSnapshot, $Texto + [Environment]::NewLine, $utf8)
}

$script:cacheArquivo = @{}
function Get-InfoArquivo {
    param([string]$Caminho)
    if (-not $Caminho) { return $null }
    if ($script:cacheArquivo.ContainsKey($Caminho)) { return $script:cacheArquivo[$Caminho] }
    $empresa = ''; $descricao = ''; $produto = ''
    try {
        $vi = (Get-Item -LiteralPath $Caminho -ErrorAction Stop).VersionInfo
        $empresa = $vi.CompanyName; $descricao = $vi.FileDescription; $produto = $vi.ProductName
    } catch {}
    $info = [pscustomobject]@{ Empresa = $empresa; Descricao = $descricao; Produto = $produto }
    $script:cacheArquivo[$Caminho] = $info
    return $info
}

$script:processos = @{}
function Get-Processos {
    $tabela = @{}
    foreach ($p in (Get-CimInstance -ClassName Win32_Process -Property ProcessId, Name, ExecutablePath, CommandLine, ParentProcessId)) {
        $tabela[[int]$p.ProcessId] = [pscustomobject]@{
            ProcId  = [int]$p.ProcessId
            Nome    = [string]$p.Name
            Caminho = [string]$p.ExecutablePath
            Comando = [string]$p.CommandLine
            Pai     = [int]$p.ParentProcessId
        }
    }
    return $tabela
}

function Format-Proc {
    param([int]$ProcId, [switch]$Completo)
    $p = $script:processos[$ProcId]
    if (-not $p) {
        $gp = Get-Process -Id $ProcId
        if ($gp) { return '{0}.exe [{1}]' -f $gp.ProcessName, $ProcId }
        return "PID $ProcId (ja encerrado)"
    }
    $texto = '{0} [{1}]' -f $p.Nome, $ProcId
    $info = Get-InfoArquivo $p.Caminho
    if ($info -and ($info.Descricao -or $info.Empresa)) {
        $texto += ' (' + (($info.Descricao, $info.Empresa | Where-Object { $_ }) -join ' - ') + ')'
    }
    if ($Completo -and $p.Caminho) { $texto += ' -> ' + $p.Caminho }
    return $texto
}

function Get-NomeProc {
    param([int]$ProcId)
    $p = $script:processos[$ProcId]
    if ($p) { return $p.Nome }
    $gp = Get-Process -Id $ProcId
    if ($gp) { return $gp.ProcessName + '.exe' }
    return "PID$ProcId"
}

function Add-Pontos {
    param([string]$Exe, [int]$Valor, [string]$Motivo)
    if (-not $Exe) { return }
    $chave = $Exe.ToLower()
    if (-not $script:pontos.ContainsKey($chave)) {
        $script:pontos[$chave] = 0
        $script:motivos[$chave] = New-Object System.Collections.Generic.List[string]
    }
    $script:pontos[$chave] += $Valor
    if (-not $script:motivos[$chave].Contains($Motivo)) { $script:motivos[$chave].Add($Motivo) }
}

function Test-Loopback {
    param([string]$Ip)
    return ($Ip -match '^(127\.|::1$|::ffff:127\.)')
}

function Get-Conexoes {
    $lista = New-Object System.Collections.Generic.List[object]
    if (Get-Command Get-NetTCPConnection -ErrorAction SilentlyContinue) {
        foreach ($c in (Get-NetTCPConnection)) {
            $lista.Add([pscustomobject]@{
                LA = [string]$c.LocalAddress; LP = [int]$c.LocalPort
                RA = [string]$c.RemoteAddress; RP = [int]$c.RemotePort
                Escuta = ([string]$c.State -eq 'Listen'); ProcId = [int]$c.OwningProcess
            })
        }
    } else {
        foreach ($linha in (netstat -ano)) {
            $partes = ($linha.Trim() -split '\s+')
            if ($partes.Count -lt 5 -or $partes[0] -ne 'TCP') { continue }
            $iL = $partes[1].LastIndexOf(':'); $iR = $partes[2].LastIndexOf(':')
            $ra = $partes[2].Substring(0, $iR).Trim('[', ']')
            $rp = [int]$partes[2].Substring($iR + 1)
            $lista.Add([pscustomobject]@{
                LA = $partes[1].Substring(0, $iL).Trim('[', ']'); LP = [int]$partes[1].Substring($iL + 1)
                RA = $ra; RP = $rp
                Escuta = ($rp -eq 0 -and ($ra -eq '0.0.0.0' -or $ra -eq '::'))
                ProcId = [int]$partes[$partes.Count - 1]
            })
        }
    }
    return $lista
}

function Get-ProcsComWinspool {
    # tasklist /m e rapido e funciona em Windows em qualquer idioma
    $saida = tasklist /m winspool.drv /fo csv /nh 2>$null
    $res = @()
    foreach ($l in $saida) {
        if ($l -notmatch '^"') { continue }
        $campos = $l.Trim('"') -split '","'
        if ($campos.Count -ge 2) { $res += [pscustomobject]@{ Nome = $campos[0]; ProcId = [int]$campos[1] } }
    }
    return $res
}

function Get-NomeAgente {
    param([string]$Texto, [int]$Porta = -1)
    foreach ($a in $AGENTES) {
        if ($Texto -and $Texto -match $a.Rx) { return $a.Nome }
        if ($Porta -ge 0 -and $a.Portas -contains $Porta) { return "$($a.Nome)? (porta $Porta tipica)" }
    }
    return $null
}

Add-Type -Namespace MonitorSpx -Name Win32 -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder s, int n);
'@ -ErrorAction SilentlyContinue

function Get-JanelaAtiva {
    try {
        $h = [MonitorSpx.Win32]::GetForegroundWindow()
        $procId = [uint32]0
        [void][MonitorSpx.Win32]::GetWindowThreadProcessId($h, [ref]$procId)
        $sb = New-Object System.Text.StringBuilder 512
        [void][MonitorSpx.Win32]::GetWindowText($h, $sb, 512)
        return [pscustomobject]@{ ProcId = [int]$procId; Titulo = $sb.ToString() }
    } catch { return $null }
}

function Copy-Compartilhado {
    param([string]$Origem, [string]$Destino)
    try {
        $fs = [IO.File]::Open($Origem, 'Open', 'Read', [IO.FileShare]'ReadWrite, Delete')
        try {
            $out = [IO.File]::Create($Destino)
            try { $fs.CopyTo($out) } finally { $out.Close() }
        } finally { $fs.Close() }
        return $true
    } catch { return $false }
}

function Get-FormatoSpool {
    param([string]$Arquivo)
    try {
        $fs = [IO.File]::OpenRead($Arquivo)
        $buf = New-Object byte[] 4096
        $n = $fs.Read($buf, 0, 4096); $fs.Close()
    } catch { return 'ilegivel' }
    if ($n -le 0) { return 'vazio' }
    $txt = [Text.Encoding]::ASCII.GetString($buf, 0, $n)

    if ($n -ge 4 -and $buf[0] -eq 0 -and $buf[1] -eq 0 -and $buf[2] -eq 1 -and $buf[3] -eq 0) { return 'EMF (spool GDI - impressao comum via driver do Windows)' }
    if ($txt.Contains(' EMF')) { return 'EMF (spool GDI - impressao comum via driver do Windows)' }
    if ($txt -match '\^XA')    { return 'ZPL (comando Zebra RAW - enviado direto por um programa/agente)' }
    if ($txt -match '(?m)^\s*SIZE\s+[\d.]+' -or ($txt -match '(?m)^\s*CLS\s*$' -and $txt -match '(?m)^\s*PRINT\s')) { return 'TSPL (comando TSC/Elgin RAW - enviado direto por um programa/agente)' }
    if ($txt -match '(?m)^N\r?$' -and $txt -match '(?m)^P\d') { return 'EPL (comando Zebra/Elgin RAW - enviado direto por um programa/agente)' }
    if ($txt.StartsWith('%PDF'))  { return 'PDF' }
    if ($txt.StartsWith('%!PS'))  { return 'PostScript' }
    if ($txt.StartsWith('PK'))    { return 'XPS (spool XPS - impressao comum via driver v4/XPS)' }
    if ($txt.Contains('@PJL'))    { return 'PJL/PCL (impressora laser)' }
    if ($buf[0] -eq 0x1B)         { return 'ESC (PCL ou ESC/POS RAW)' }
    return 'desconhecido'
}

function Get-TextosShd {
    param([string]$Arquivo)
    try { $bytes = [IO.File]::ReadAllBytes($Arquivo) } catch { return @() }
    $u = [Text.Encoding]::Unicode.GetString($bytes)
    $achados = [regex]::Matches($u, '[\x20-\x7E\u00C0-\u00FF]{3,}') | ForEach-Object { $_.Value.Trim() } | Where-Object { $_.Length -ge 3 }
    return @($achados | Select-Object -Unique)
}

# ---------------------------------------------------------------------------
# Correlacao: chamada quando uma impressao e detectada
# ---------------------------------------------------------------------------
function Invoke-Correlacao {
    param([string]$Motivo)
    $agora = Get-Date
    if (($agora - $script:ultimaCorrelacao).TotalSeconds -lt 3) { return }
    $script:ultimaCorrelacao = $agora
    $limite = $agora.AddSeconds(-$JanelaSegundos)

    Write-Log 'CORRELACAO' "===== Impressao detectada ($Motivo). Quem estava ativo? =====" Magenta
    $registro = [ordered]@{ Hora = $agora.ToString('HH:mm:ss'); Motivo = $Motivo; Detalhes = New-Object System.Collections.Generic.List[string] }

    # 1) Janela em primeiro plano
    $janela = Get-JanelaAtiva
    if ($janela -and $janela.ProcId -gt 0) {
        $t = "Janela ativa: $(Format-Proc $janela.ProcId) titulo='$($janela.Titulo)'"
        Write-Log '  janela' $t Magenta; $registro.Detalhes.Add($t)
        Add-Pontos (Get-NomeProc $janela.ProcId) 2 'estava em primeiro plano quando imprimiu'
    }

    # 2) Conexoes locais recentes (pagina web -> agente de impressao)
    foreach ($c in ($script:recentesConn | Where-Object { $_.Hora -ge $limite })) {
        $t = "Conexao local recente: $($c.Origem) -> porta $($c.Porta) de $($c.Destino)"
        Write-Log '  conexao' $t Magenta; $registro.Detalhes.Add($t)
        Add-Pontos $c.DestinoExe 5 "recebeu conexao local na porta $($c.Porta) pouco antes da impressao"
        Add-Pontos $c.OrigemExe 1 "abriu conexao local para $($c.DestinoExe) pouco antes da impressao"
    }

    # 3) Processos que nasceram pouco antes
    foreach ($p in ($script:recentesProc | Where-Object { $_.Hora -ge $limite })) {
        $t = "Processo iniciado pouco antes: $($p.Texto)"
        Write-Log '  novo proc' $t Magenta; $registro.Detalhes.Add($t)
        Add-Pontos $p.Exe 3 'iniciou pouco antes da impressao'
    }

    # 4) Quem tem a biblioteca de impressao do Windows carregada
    foreach ($w in (Get-ProcsComWinspool)) {
        if ($w.ProcId -eq $PID -or $w.Nome -match $IGNORAR_WINSPOOL) { continue }
        $t = "Tem winspool.drv carregado: $(Format-Proc $w.ProcId)"
        Write-Log '  winspool' $t DarkMagenta; $registro.Detalhes.Add($t)
        Add-Pontos $w.Nome 1 'tinha winspool.drv (API de impressao) carregada'
    }

    $script:correlacoes.Add([pscustomobject]$registro)
}

# ---------------------------------------------------------------------------
# Snapshot inicial
# ---------------------------------------------------------------------------
function New-SnapshotInicial {
    Write-Host ''
    Write-Host 'Coletando informacoes iniciais do computador...' -ForegroundColor Cyan
    Write-Snapshot "SNAPSHOT INICIAL - $(Get-Date)  -  Computador: $env:COMPUTERNAME  -  Usuario: $env:USERNAME  -  Admin: $ehAdmin"
    Write-Snapshot ('=' * 100)

    Write-Snapshot "`r`n### IMPRESSORAS INSTALADAS"
    $imps = Get-CimInstance Win32_Printer
    foreach ($i in $imps) {
        Write-Snapshot ("- {0}`r`n    Driver: {1} | Porta: {2} | Processador: {3} | Tipo de dados: {4} | Padrao: {5} | Manter impressos: {6}" -f `
            $i.Name, $i.DriverName, $i.PortName, $i.PrintProcessor, $i.PrintJobDataType, $i.Default, $i.KeepPrintedJobs)
    }

    Write-Snapshot "`r`n### PORTAS DE IMPRESSORA"
    foreach ($pp in (Get-CimInstance Win32_TCPIPPrinterPort)) {
        Write-Snapshot ("- {0}: {1}:{2} protocolo={3}" -f $pp.Name, $pp.HostAddress, $pp.PortNumber, $pp.Protocol)
    }
    if (Get-Command Get-PrinterPort -ErrorAction SilentlyContinue) {
        foreach ($pp in (Get-PrinterPort)) { Write-Snapshot ("- {0} ({1}) {2}" -f $pp.Name, $pp.PortMonitor, $pp.Description) }
    }

    Write-Snapshot "`r`n### PROGRAMAS ESCUTANDO PORTAS LOCAIS (possiveis agentes de impressao para sites)"
    $conns = Get-Conexoes
    foreach ($c in ($conns | Where-Object { $_.Escuta } | Sort-Object LP -Unique)) {
        $texto = Format-Proc $c.ProcId -Completo
        $p = $script:processos[$c.ProcId]
        $agente = Get-NomeAgente ($texto + ' ' + $(if ($p) { $p.Comando })) $c.LP
        $linha = "- {0}:{1}  {2}" -f $c.LA, $c.LP, $texto
        if ($agente) {
            $linha += "   <<< POSSIVEL AGENTE: $agente"
            Write-Log 'AGENTE?' "Porta $($c.LP): $texto  ->  $agente" Yellow
            Add-Pontos (Get-NomeProc $c.ProcId) 1 "agente de impressao conhecido escutando porta $($c.LP)"
        }
        Write-Snapshot $linha
    }

    Write-Snapshot "`r`n### PROCESSOS COM PALAVRAS-CHAVE ($($PALAVRAS -join ', '))"
    foreach ($p in ($script:processos.Values | Sort-Object Nome)) {
        if (($p.Nome + ' ' + $p.Caminho + ' ' + $p.Comando) -match $rxPalavras) {
            Write-Snapshot ("- {0}`r`n    cmd: {1}" -f (Format-Proc $p.ProcId -Completo), $p.Comando)
            if ($p.Comando -match '(?i)--kiosk-printing') {
                Write-Log 'NAVEGADOR' "$(Format-Proc $p.ProcId) esta com --kiosk-printing (imprime direto, sem dialogo!)" Yellow
                Add-Pontos $p.Nome 3 'navegador aberto com --kiosk-printing (impressao silenciosa)'
            }
        }
    }

    Write-Snapshot "`r`n### PROCESSOS COM winspool.drv (API de impressao) CARREGADA AGORA"
    foreach ($w in (Get-ProcsComWinspool)) { Write-Snapshot ("- " + (Format-Proc $w.ProcId -Completo)) }

    Write-Snapshot "`r`n### SERVICOS COM PALAVRAS-CHAVE"
    foreach ($s in (Get-CimInstance Win32_Service)) {
        if (($s.Name + ' ' + $s.DisplayName + ' ' + $s.PathName) -match $rxPalavras) {
            Write-Snapshot ("- {0} ({1}) [{2}/{3}]`r`n    {4}" -f $s.DisplayName, $s.Name, $s.State, $s.StartMode, $s.PathName)
        }
    }

    Write-Snapshot "`r`n### PROGRAMAS INSTALADOS COM PALAVRAS-CHAVE"
    $chavesUninstall = @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*',
        'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*')
    foreach ($ap in (Get-ItemProperty $chavesUninstall | Where-Object { $_.DisplayName } | Sort-Object DisplayName -Unique)) {
        if (($ap.DisplayName + ' ' + $ap.Publisher + ' ' + $ap.InstallLocation) -match $rxPalavras) {
            Write-Snapshot ("- {0} {1} ({2})  {3}" -f $ap.DisplayName, $ap.DisplayVersion, $ap.Publisher, $ap.InstallLocation)
            $ag = Get-NomeAgente ($ap.DisplayName + ' ' + $ap.Publisher)
            if ($ag) { Write-Log 'INSTALADO' "$($ap.DisplayName) -> $ag" Yellow }
        }
    }

    Write-Snapshot "`r`n### INICIALIZACAO AUTOMATICA (Run / Startup / Tarefas) COM PALAVRAS-CHAVE"
    foreach ($rk in @('HKCU:\Software\Microsoft\Windows\CurrentVersion\Run', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run',
                      'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run')) {
        $props = Get-ItemProperty $rk
        if ($props) {
            foreach ($pr in $props.PSObject.Properties) {
                if ($pr.Name -like 'PS*') { continue }
                if (($pr.Name + ' ' + $pr.Value) -match $rxPalavras) { Write-Snapshot ("- [{0}] {1} = {2}" -f $rk, $pr.Name, $pr.Value) }
            }
        }
    }
    foreach ($pasta in @([Environment]::GetFolderPath('Startup'), [Environment]::GetFolderPath('CommonStartup'))) {
        foreach ($f in (Get-ChildItem -LiteralPath $pasta)) { Write-Snapshot ("- [Startup] {0}" -f $f.FullName) }
    }
    if (Get-Command Get-ScheduledTask -ErrorAction SilentlyContinue) {
        foreach ($t in (Get-ScheduledTask)) {
            $acoes = ($t.Actions | ForEach-Object { "$($_.Execute) $($_.Arguments)" }) -join ' ; '
            if (($t.TaskName + ' ' + $acoes) -match $rxPalavras) { Write-Snapshot ("- [Tarefa] {0}{1} -> {2}" -f $t.TaskPath, $t.TaskName, $acoes) }
        }
    }
    Write-Host "Snapshot salvo em: $arqSnapshot" -ForegroundColor Cyan
}

# ---------------------------------------------------------------------------
# Manter documentos impressos (opcional)
# ---------------------------------------------------------------------------
function Set-ManterImpressos {
    param([string]$Nome, [bool]$Ligar)
    $sinal = if ($Ligar) { '+KeepPrintedJobs' } else { '-KeepPrintedJobs' }
    & rundll32.exe 'printui.dll,PrintUIEntry' /Xs /n $Nome attributes $sinal
    Start-Sleep -Milliseconds 800
}

# ---------------------------------------------------------------------------
# Inicio
# ---------------------------------------------------------------------------
Clear-Host
Write-Host '==========================================================================' -ForegroundColor Green
Write-Host '  MONITOR DE IMPRESSAO SPX - descobre qual programa manda a impressao' -ForegroundColor Green
Write-Host '==========================================================================' -ForegroundColor Green
Write-Host "Saida: $sessao"
if (-not $ehAdmin) { Write-Host 'ATENCAO: sem Administrador -> spool e alguns processos nao serao lidos.' -ForegroundColor Red }

$script:processos = Get-Processos
New-SnapshotInicial

# Log do PrintService
wevtutil sl $LOG_PRINTSERVICE /e:true 2>$null | Out-Null
$ultimoEvento = 0
$ev = Get-WinEvent -LogName $LOG_PRINTSERVICE -MaxEvents 1
if ($ev) { $ultimoEvento = $ev.RecordId }

# Spool
$dirSpool = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers').DefaultSpoolDirectory
if (-not $dirSpool) { $dirSpool = Join-Path $env:SystemRoot 'System32\spool\PRINTERS' }
$spoolVisto = @{}
foreach ($f in (Get-ChildItem -LiteralPath $dirSpool -File)) { $spoolVisto[$f.Name] = "$($f.Length)|$($f.LastWriteTimeUtc.Ticks)" }

# Estado inicial
$connsVistas = @{}
foreach ($c in (Get-Conexoes)) { $connsVistas["$($c.LA):$($c.LP)>$($c.RA):$($c.RP)"] = $true }
$jobsVistos = @{}
foreach ($j in (Get-CimInstance Win32_PrintJob)) { $jobsVistos["$($j.Name)|$($j.TimeSubmitted)"] = $true }

if ($ManterJobs) {
    $alvos = if ($Impressora) { @($Impressora) } else { @(Get-CimInstance Win32_Printer | Where-Object { -not $_.KeepPrintedJobs } | ForEach-Object { $_.Name }) }
    foreach ($a in $alvos) {
        Set-ManterImpressos $a $true
        $script:impressorasAlteradas += $a
        Write-Log 'CONFIG' "Ligado 'Manter documentos impressos' em: $a (sera desligado ao sair)" DarkYellow
    }
}

Write-Host ''
Write-Host 'MONITORANDO. Agora va no SPX e imprima 2 ou 3 etiquetas normalmente.' -ForegroundColor Green
Write-Host "Pressione Q para encerrar e gerar o RESUMO (ou Ctrl+C)." -ForegroundColor Green
Write-Host ''

$fim = if ($DuracaoMinutos -gt 0) { (Get-Date).AddMinutes($DuracaoMinutos) } else { [datetime]::MaxValue }
$tick = 0

function Invoke-Tick {
    $agora = Get-Date
    $limpeza = $agora.AddSeconds(-($JanelaSegundos * 2))
    foreach ($lista in @($script:recentesProc, $script:recentesConn)) {
        for ($i = $lista.Count - 1; $i -ge 0; $i--) { if ($lista[$i].Hora -lt $limpeza) { $lista.RemoveAt($i) } }
    }

    # --- 1) Processos -------------------------------------------------------
    $novos = Get-Processos
    foreach ($id in $novos.Keys) {
        if ($script:processos.ContainsKey($id)) { continue }
        $p = $novos[$id]
        $script:processos[$id] = $p
        if ($p.Pai -eq $PID -or $p.Nome -match $IGNORAR_NOVOS) { continue }
        $nomePai = if ($novos.ContainsKey($p.Pai)) { $novos[$p.Pai].Nome } else { "PID $($p.Pai)" }
        $texto = "$(Format-Proc $id -Completo)  (pai: $nomePai)"
        $interessante = ($p.Nome + ' ' + $p.Caminho + ' ' + $p.Comando) -match $rxPalavras
        $cor = if ($interessante) { 'Yellow' } else { 'DarkGray' }
        Write-Log 'NOVO PROCESSO' $texto $cor
        if ($p.Comando) { Write-Log '  cmd' $p.Comando $cor }
        if ($p.Comando -match '(?i)PrintBackendService|--kiosk-printing|splwow64') {
            Write-Log '  >>>' 'Processo ligado a impressao do navegador / Windows!' Yellow
        }
        $script:recentesProc.Add([pscustomobject]@{ Hora = $agora; Exe = $p.Nome; Texto = $texto })
    }
    foreach ($id in @($script:processos.Keys)) {
        if (-not $novos.ContainsKey($id)) {
            $p = $script:processos[$id]
            if ($p.Nome -notmatch $IGNORAR_NOVOS -and $p.Pai -ne $PID) { Write-Log 'FIM PROCESSO' ('{0} [{1}]' -f $p.Nome, $id) DarkGray }
            $script:processos.Remove($id)
        }
    }

    # --- 2) Conexoes TCP ----------------------------------------------------
    $conns = Get-Conexoes
    $escutando = @{}
    foreach ($c in $conns) { if ($c.Escuta) { $escutando[$c.LP] = $c.ProcId } }
    $atuais = @{}
    foreach ($c in $conns) {
        if ($c.Escuta) { continue }
        $chave = "$($c.LA):$($c.LP)>$($c.RA):$($c.RP)"
        $atuais[$chave] = $true
        if ($connsVistas.ContainsKey($chave)) { continue }
        $connsVistas[$chave] = $true
        if ($c.ProcId -eq $PID) { continue }

        if ((Test-Loopback $c.RA) -and $escutando.ContainsKey($c.RP)) {
            $servidor = $escutando[$c.RP]
            if ($servidor -eq $c.ProcId) { continue }             # lado servidor / conversa interna
            if ($escutando.ContainsKey($c.LP) -and $escutando[$c.LP] -eq $c.ProcId) { continue }
            $origem = Format-Proc $c.ProcId
            $destino = Format-Proc $servidor -Completo
            $agente = Get-NomeAgente ($destino + ' ' + $(if ($script:processos[$servidor]) { $script:processos[$servidor].Comando })) $c.RP
            $msg = "$origem  ->  127.0.0.1:$($c.RP)  =  $destino"
            if ($agente) { $msg += "   <<< $agente" }
            Write-Log 'CONEXAO LOCAL' $msg $(if ($agente) { 'Yellow' } else { 'Cyan' })
            $script:recentesConn.Add([pscustomobject]@{
                Hora = $agora; Porta = $c.RP; Origem = $origem; OrigemExe = (Get-NomeProc $c.ProcId)
                Destino = $destino; DestinoExe = (Get-NomeProc $servidor)
            })
        } elseif ($PORTAS_IMPRESSORA_REDE -contains $c.RP -and -not (Test-Loopback $c.RA)) {
            Write-Log 'IMPRESSORA REDE' "$(Format-Proc $c.ProcId -Completo)  ->  $($c.RA):$($c.RP)  (envio direto para impressora de rede!)" Yellow
            Add-Pontos (Get-NomeProc $c.ProcId) 5 "conectou direto na impressora de rede $($c.RA):$($c.RP)"
            Invoke-Correlacao "conexao direta com impressora $($c.RA):$($c.RP)"
        }
    }
    foreach ($k in @($connsVistas.Keys)) { if (-not $atuais.ContainsKey($k)) { $connsVistas.Remove($k) } }

    # --- 3) Fila de impressao -----------------------------------------------
    foreach ($j in (Get-CimInstance Win32_PrintJob)) {
        $chave = "$($j.Name)|$($j.TimeSubmitted)"
        if ($jobsVistos.ContainsKey($chave)) { continue }
        $jobsVistos[$chave] = $true
        $script:totalJobs++
        Write-Log 'TRABALHO NA FILA' ("'{0}'  documento='{1}'  dono={2}  origem={3}  tipo={4}  paginas={5}  bytes={6}  status={7}" -f `
            $j.Name, $j.Document, $j.Owner, $j.HostPrintQueue, $j.DataType, $j.TotalPages, $j.Size, $j.Status) Green
        $agDoc = Get-NomeAgente $j.Document
        if ($agDoc) { Write-Log '  >>>' "O nome do documento indica: $agDoc" Yellow }
        Invoke-Correlacao "trabalho '$($j.Document)' em $($j.Name)"
    }

    # --- 4) Arquivos de spool -----------------------------------------------
    foreach ($f in (Get-ChildItem -LiteralPath $dirSpool -File)) {
        $assinatura = "$($f.Length)|$($f.LastWriteTimeUtc.Ticks)"
        if ($spoolVisto[$f.Name] -eq $assinatura) { continue }
        $spoolVisto[$f.Name] = $assinatura
        if ($f.Length -eq 0) { continue }
        $destino = Join-Path $pastaSpool ((Get-Date -Format 'HHmmss-fff') + '_' + $f.Name)
        if (-not (Copy-Compartilhado $f.FullName $destino)) {
            Write-Log 'SPOOL' "Nao consegui copiar $($f.Name) (bloqueado)" DarkYellow
            continue
        }
        if ($f.Extension -ieq '.SHD') {
            $textos = (Get-TextosShd $destino) -join ' | '
            Write-Log 'SPOOL .SHD' "$($f.Name): $textos" Green
        } else {
            $formato = Get-FormatoSpool $destino
            $script:formatos[$formato] = 1 + [int]$script:formatos[$formato]
            Write-Log 'SPOOL .SPL' "$($f.Name) ($($f.Length) bytes) formato: $formato  -> copia: $destino" Green
            if ($formato -match '^(ZPL|TSPL|EPL)') {
                $previa = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($destino))
                if ($previa.Length -gt 300) { $previa = $previa.Substring(0, 300) }
                Write-Log '  inicio' ($previa -replace '[\r\n]+', ' \n ') DarkGreen
            }
            Invoke-Correlacao "arquivo de spool $($f.Name)"
        }
    }
    foreach ($k in @($spoolVisto.Keys)) { if (-not (Test-Path -LiteralPath (Join-Path $dirSpool $k))) { $spoolVisto.Remove($k) } }

    # --- 5) Log do servico de impressao -------------------------------------
    $evs = Get-WinEvent -LogName $LOG_PRINTSERVICE -MaxEvents 30 | Where-Object { $_.RecordId -gt $script:ultimoEvento } | Sort-Object RecordId
    foreach ($e in $evs) {
        $script:ultimoEvento = $e.RecordId
        $msg = ($e.Message -replace '\s+', ' ')
        if ($msg.Length -gt 400) { $msg = $msg.Substring(0, 400) + '...' }
        Write-Log "PRINTSERVICE $($e.Id)" $msg $(if ($e.Id -eq 307) { 'Green' } else { 'DarkGreen' })
        if ($e.Id -eq 307) { Invoke-Correlacao 'evento 307 (documento impresso)' }
    }
}
$script:ultimoEvento = $ultimoEvento

function Write-Resumo {
    $l = New-Object System.Collections.Generic.List[string]
    $l.Add("RESUMO DO MONITOR DE IMPRESSAO SPX - $(Get-Date)")
    $l.Add(('=' * 100))
    $l.Add("Trabalhos de impressao vistos na fila: $script:totalJobs")
    $l.Add("Momentos de impressao correlacionados: $($script:correlacoes.Count)")
    $l.Add('')
    $l.Add('FORMATOS DOS ARQUIVOS DE SPOOL:')
    if ($script:formatos.Count -eq 0) { $l.Add('  (nenhum arquivo de spool capturado - rode como Administrador e/ou use -ManterJobs)') }
    foreach ($k in $script:formatos.Keys) { $l.Add("  $($script:formatos[$k])x  $k") }
    $l.Add('')
    $l.Add('RANKING DE SUSPEITOS (quanto maior a pontuacao, mais provavel ser o programa que imprime):')
    $ranking = $script:pontos.GetEnumerator() | Sort-Object Value -Descending
    $pos = 0
    foreach ($r in $ranking) {
        $pos++
        $caminho = ($script:cacheArquivo.Keys | Where-Object { (Split-Path $_ -Leaf) -ieq $r.Key } | Select-Object -First 1)
        $l.Add(("  {0,2}. {1,-35} {2,4} pts  {3}" -f $pos, $r.Key, $r.Value, $caminho))
        foreach ($m in $script:motivos[$r.Key]) { $l.Add("        - $m") }
        if ($pos -ge 15) { break }
    }
    $l.Add('')
    $l.Add('COMO INTERPRETAR:')
    $l.Add('  * Se o 1o lugar recebeu "conexao local na porta X": o SPX (pagina web) manda a etiqueta para')
    $l.Add('    esse programa, e ELE imprime. Esse e o "programa de impressao" que voce procura.')
    $l.Add('  * Se o spool e ZPL/TSPL/EPL: a etiqueta vai como comando RAW direto para a impressora termica,')
    $l.Add('    tipico de agentes (Lodop, Zebra Browser Print, QZ Tray...) ou de app proprio do SPX.')
    $l.Add('  * Se o spool e EMF/XPS e o 1o lugar e o navegador (chrome/msedge): quem imprime e o proprio')
    $l.Add('    navegador (dialogo de impressao ou --kiosk-printing); nao ha programa extra.')
    $l.Add('  * splwow64.exe aparecendo = um programa 32 bits imprimindo num Windows 64 bits (veja quem o iniciou).')
    $l.Add('')
    $l.Add('DETALHE DE CADA IMPRESSAO:')
    foreach ($c in $script:correlacoes) {
        $l.Add("  [$($c.Hora)] $($c.Motivo)")
        foreach ($d in $c.Detalhes) { $l.Add("      $d") }
    }
    [IO.File]::WriteAllLines($arqResumo, $l, $utf8)
    $script:eventos | Export-Csv -Path $arqCsv -NoTypeInformation -Encoding UTF8 -Delimiter ';'

    Write-Host ''
    Write-Host '==========================================================================' -ForegroundColor Green
    $l | Select-Object -First 40 | ForEach-Object { Write-Host $_ }
    Write-Host '==========================================================================' -ForegroundColor Green
    Write-Host "Arquivos gerados em: $sessao" -ForegroundColor Green
    Write-Host '  RESUMO.txt, log.txt, eventos.csv, snapshot-inicial.txt, spool-copiado\' -ForegroundColor Green
}

try {
    while ((Get-Date) -lt $fim) {
        Invoke-Tick
        $tick++
        $sair = $false
        try {
            while ([Console]::KeyAvailable) {
                $tecla = [Console]::ReadKey($true)
                if ($tecla.Key -eq 'Q') { $sair = $true }
            }
        } catch {}
        if ($sair) { break }
        Start-Sleep -Milliseconds $IntervaloMs
    }
} finally {
    foreach ($a in $script:impressorasAlteradas) {
        Set-ManterImpressos $a $false
        Write-Host "Desligado 'Manter documentos impressos' em: $a" -ForegroundColor DarkYellow
    }
    Write-Resumo
    try { Invoke-Item $sessao } catch {}
}

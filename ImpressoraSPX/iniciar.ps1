# Impressora SPX: verifica, compila (cache por hash) e roda, tudo dentro do PowerShell do Windows (nenhum .exe novo).
# Uso:  iniciar.ps1 [-Verificar] [-SemJanela] [outros argumentos]
# Os fontes em src\*.cs viram uma DLL em <dados>\impressora-spx-<hash8>.dll; nas próximas vezes ela só é carregada.
param(
  [switch]$Verificar,
  [switch]$SemJanela,
  [Parameter(ValueFromRemainingArguments = $true)]$Resto
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$pastaApp = Split-Path -Parent $MyInvocation.MyCommand.Path
$dados = $env:IMPRESSORA_SPX_DADOS
if ([string]::IsNullOrEmpty($dados)) { $dados = Join-Path $env:LOCALAPPDATA 'ImpressoraSPX' }
$resto = @($Resto | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })

function Grave-Erro([string]$texto) {
  try {
    $null = New-Item -ItemType Directory -Force $dados
    Set-Content -Path (Join-Path $dados 'erro.txt') -Value $texto -Encoding UTF8
  } catch {}
  # No modo restrito do PowerShell nem esta linha é permitida: o erro dela não pode trocar a mensagem já gravada
  try { [Console]::Error.WriteLine($texto) } catch {}
}

try {
  # O compilador do .NET precisa do PowerShell completo; sem isso (política da empresa) não há o que fazer aqui
  if ($ExecutionContext.SessionState.LanguageMode -ne 'FullLanguage') {
    Grave-Erro ("A Impressora SPX não pode abrir neste computador.`r`nO PowerShell está em modo restrito (" + $ExecutionContext.SessionState.LanguageMode + ").`r`nPeça ajuda ao suporte de TI.")
    exit 1
  }
  $null = New-Item -ItemType Directory -Force $dados
  $fontes = @(Get-ChildItem (Join-Path $pastaApp 'src') -Filter '*.cs' | Sort-Object { $_.Name } -CaseSensitive:$false | Select-Object -ExpandProperty FullName)
  if ($fontes.Count -eq 0) { throw 'não achei os arquivos da pasta src. A pasta do programa está incompleta; copie a pasta inteira de novo.' }
  $ms = New-Object IO.MemoryStream
  foreach ($f in $fontes) { $b = [IO.File]::ReadAllBytes($f); $ms.Write($b, 0, $b.Length) }
  $sha = [Security.Cryptography.SHA256]::Create()
  $hash = (($sha.ComputeHash($ms.ToArray()) | ForEach-Object { $_.ToString('x2') }) -join '').Substring(0, 8)
  $dll = Join-Path $dados "impressora-spx-$hash.dll"
  # DLL estragada (cópia interrompida, disco cheio): apaga para montar de novo
  $valida = { try { $null = [Reflection.AssemblyName]::GetAssemblyName($dll); $true } catch { $false } }
  if ((Test-Path $dll) -and -not (& $valida)) { try { Remove-Item $dll -Force } catch {} }
  if (-not (Test-Path $dll)) {
    $fw = [Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
    $wm = Join-Path $env:WINDIR 'System32\WinMetadata'
    $refs = @(
      (Join-Path $fw 'System.dll'), (Join-Path $fw 'System.Core.dll'), (Join-Path $fw 'System.Runtime.dll'), (Join-Path $fw 'System.Runtime.WindowsRuntime.dll'),
      (Join-Path $fw 'System.Drawing.dll'), (Join-Path $fw 'System.Web.Extensions.dll'),
      (Join-Path $fw 'System.Windows.Forms.dll'), (Join-Path $fw 'System.Security.dll'),
      (Join-Path $wm 'Windows.Data.winmd'), (Join-Path $wm 'Windows.Storage.winmd'),
      (Join-Path $wm 'Windows.Foundation.winmd'), (Join-Path $wm 'Windows.Graphics.winmd'))
    $novo = Join-Path $dados "impressora-spx-$hash.$PID.novo.dll"     # um nome por processo: duas montagens ao mesmo tempo não se atrapalham
    # Compilador C# do próprio .NET do Windows (o Add-Type não aceita as referências .winmd do leitor de PDF)
    $comp = New-Object Microsoft.CSharp.CSharpCodeProvider
    $par = New-Object System.CodeDom.Compiler.CompilerParameters
    $par.OutputAssembly = $novo; $par.GenerateExecutable = $false; $par.GenerateInMemory = $false
    $par.CompilerOptions = '/optimize /platform:anycpu'
    foreach ($r in $refs) { $null = $par.ReferencedAssemblies.Add($r) }
    $res = $comp.CompileAssemblyFromFile($par, [string[]]$fontes)
    if ($res.Errors.HasErrors) {
      throw ('o programa não compilou. Detalhe: ' + (($res.Errors | Where-Object { -not $_.IsWarning } | Select-Object -First 3 | ForEach-Object { $_.ToString() }) -join ' / '))
    }
    try { Move-Item $novo $dll -Force -ErrorAction Stop }
    catch {
      # Outro processo terminou primeiro e a DLL dele já está em uso: vale a dele
      Remove-Item $novo -Force -ErrorAction SilentlyContinue
      if (-not (& $valida)) { throw }
    }
    Get-ChildItem $dados -Filter 'impressora-spx-*.dll' | Where-Object { $_.Name -match '^impressora-spx-[0-9a-f]{8}\.dll$' -and $_.FullName -ne $dll } |
      ForEach-Object { try { Remove-Item $_.FullName -Force } catch {} }   # versão antiga em uso por outro programa aberto: fica para a próxima
  }
  $null = [Reflection.Assembly]::LoadFrom($dll)
  if ($Verificar) { $codigo = [ImpressoraSpx.Programa]::Executar($pastaApp, [string[]]@('--verificar')) }
  elseif ($SemJanela) { $codigo = [ImpressoraSpx.Programa]::Executar($pastaApp, [string[]](@('--sem-janela') + $resto)) }
  else { $codigo = [ImpressoraSpx.Programa]::Executar($pastaApp, [string[]]$resto) }
  exit $codigo
}
catch {
  Grave-Erro ("A Impressora SPX não conseguiu abrir.`r`nMotivo: " + $_.Exception.Message + "`r`nO que fazer: feche o programa e abra de novo. Se continuar, copie a pasta inteira do programa outra vez ou chame o suporte e mostre este arquivo.")
  exit 1
}

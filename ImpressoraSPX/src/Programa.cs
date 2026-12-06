// Ponto de entrada chamado pelo iniciar.ps1:  [ImpressoraSpx.Programa]::Executar($pastaApp, $argumentos)
// Argumentos: --verificar | --sem-janela | --https-criar | --https-confiar | --https-remover
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ImpressoraSpx
{
    public static class Programa
    {
        public const string NomeMutex = "Local\\ImpressoraSPX";
        public const string NomeMostrar = "Local\\ImpressoraSPX-Mostrar";
        static Mutex unico;

        public static int Executar(string pastaApp, string[] args)
        {
            List<string> a = new List<string>();
            if (args != null) foreach (string s in args) if (s != null) a.Add(s.Trim().ToLowerInvariant());
            try
            {
                Pastas.Iniciar(pastaApp);

                if (a.Contains("--https-criar")) { Https.Criar(); Console.WriteLine("Certificado criado em " + Pastas.Dados); return 0; }
                if (a.Contains("--https-confiar"))
                {
                    bool ok = Https.Confiar();
                    Console.WriteLine(ok ? "Pronto: certificado confiado. Feche e abra a Impressora SPX de novo." : "O certificado não foi confiado.");
                    return ok ? 0 : 1;
                }
                if (a.Contains("--https-remover")) { Https.Remover(); Console.WriteLine("HTTPS removido."); return 0; }
                if (a.Contains("--verificar")) return Verificar();

                bool semJanela = a.Contains("--sem-janela");

                bool novo;
                unico = new Mutex(true, NomeMutex, out novo);
                if (!novo)
                {
                    // Já está aberto: mostra a janela que existe
                    try { EventWaitHandle.OpenExisting(NomeMostrar).Set(); } catch { }
                    return 0;
                }

                Log.Info("---- Impressora SPX abriu (versão " + Versao() + ", pasta " + pastaApp + ")");
                Pastas.Limpar();
                Config.Carregar();
                Estado.CarregarContagem();
                Respostas.Iniciar();

                string erro = Servidor.Iniciar();
                if (erro != null)
                {
                    Log.Info(erro);
                    Pastas.GravarErro(erro);
                    if (!semJanela) MessageBox.Show(erro, "Impressora SPX", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }
                Pastas.ApagarErro();
                Monitor.Iniciar();
                Fila.Iniciar();

                if (semJanela)
                {
                    Thread.Sleep(Timeout.Infinite);
                    return 0;
                }

                // A janela precisa de um fio STA (o PowerShell foi aberto em MTA, que o leitor de PDF prefere)
                Exception falhaJanela = null;
                Thread ui = new Thread(delegate()
                {
                    try
                    {
                        Application.EnableVisualStyles();
                        try { Application.SetCompatibleTextRenderingDefault(false); } catch { }
                        Application.Run(new Janela());
                    }
                    catch (Exception ex) { falhaJanela = ex; }
                });
                ui.SetApartmentState(ApartmentState.STA);
                ui.Name = "Janela";
                ui.Start();
                ui.Join();
                Servidor.Parar();
                if (falhaJanela != null)
                {
                    Log.Info("A janela fechou com erro: " + falhaJanela);
                    Pastas.GravarErro("A Impressora SPX fechou com erro.\r\nMotivo: " + falhaJanela.Message);
                    return 1;
                }
                Log.Info("---- Impressora SPX fechou (botão Sair).");
                return 0;
            }
            catch (Exception ex)
            {
                try { Log.Info("Erro ao abrir: " + ex); } catch { }
                Pastas.GravarErro("A Impressora SPX não conseguiu abrir.\r\nMotivo: " + ex.Message +
                    "\r\nO que fazer: feche o programa e abra de novo. Se continuar, copie a pasta inteira do programa outra vez ou chame o suporte e mostre este arquivo.");
                return 1;
            }
            finally
            {
                if (unico != null) { try { unico.ReleaseMutex(); } catch { } }
            }
        }

        public static string Versao()
        {
            try { return Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location).Replace("impressora-spx-", ""); }
            catch { return "?"; }
        }

        // Chamado pelo Impressora SPX.cmd antes de abrir. 0 = pode abrir; 1 = erro.txt explica.
        static int Verificar()
        {
            Mutex m;
            if (Mutex.TryOpenExisting(NomeMutex, out m)) { m.Dispose(); return 0; }   // já aberto: o .cmd só vai mostrar a janela

            string erroPdf;
            if (!Pdf.Disponivel(out erroPdf))
            {
                Pastas.GravarErro("A Impressora SPX não pode abrir neste computador.\r\nO leitor de PDF do Windows não está disponível (precisa de Windows 10 ou 11).\r\nDetalhe: " + erroPdf);
                return 1;
            }
            if (!Servidor.PortaLivre())
            {
                Pastas.GravarErro(Servidor.MensagemPortaEmUso());
                return 1;
            }
            Pastas.ApagarErro();
            return 0;
        }
    }

    // "Abrir junto com o Windows": atalho em shell:startup apontando para o Impressora SPX.cmd
    public static class Inicio
    {
        static string Atalho
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Impressora SPX.lnk"); }
        }

        public static bool Ligado { get { return File.Exists(Atalho); } }

        public static void Ligar(bool ligar)
        {
            if (!ligar) { try { File.Delete(Atalho); } catch { } Log.Info("Abrir junto com o Windows: desligado."); return; }
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object sh = Activator.CreateInstance(t);
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { Atalho });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { Path.Combine(Pastas.App, "Impressora SPX.cmd") });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Pastas.App });
            lt.InvokeMember("WindowStyle", BindingFlags.SetProperty, null, lnk, new object[] { 7 });   // minimizada
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "Impressora SPX" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            Log.Info("Abrir junto com o Windows: ligado.");
        }
    }
}

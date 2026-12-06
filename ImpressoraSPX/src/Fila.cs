// Fila de etiquetas: cada pedido do SPX vira <id>.pdf + <id>.json em fila\. Saem em ordem de chegada.
// Se a impressora não pode imprimir, ficam guardadas e saem sozinhas quando ela volta.
// Também tem o Monitor, que olha o estado da impressora a cada 2 segundos.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;

namespace ImpressoraSpx
{
    public class Trabalho
    {
        public string Id { get; set; }
        public string Chegada { get; set; }      // yyyy-MM-dd HH:mm:ss
        public double Largura { get; set; }      // mm (0 = tamanho do PDF)
        public double Altura { get; set; }
        public int Inicio { get; set; }
        public int Fim { get; set; }
        public int Copias { get; set; }
        public int Orientacao { get; set; }
        public int Escala { get; set; }
        public bool Teste { get; set; }
        public long Tamanho { get; set; }

        public Trabalho()
        {
            Inicio = 1; Copias = 1; Escala = 100;
        }
    }

    public static class Monitor
    {
        static Thread fio;
        public static readonly AutoResetEvent Acordar = new AutoResetEvent(false);

        public static void Iniciar()
        {
            Atualizar();
            fio = new Thread(Rodar);
            fio.IsBackground = true;
            fio.Name = "Monitor da impressora";
            fio.Start();
        }

        static void Rodar()
        {
            while (true)
            {
                Acordar.WaitOne(2000);
                try { Atualizar(); Estado.ConferirDia(); Respostas.Conferir(); }
                catch (Exception ex) { Log.Info("Monitor: " + ex.Message); }
            }
        }

        // Escolhe a impressora (a guardada no config, ou a única USB) e lê o estado dela
        public static void Atualizar()
        {
            List<InfoImpressora> usb = Impressora.ListarUsb();
            List<string> nomes = new List<string>();
            foreach (InfoImpressora i in usb) nomes.Add(i.Nome);

            string escolhida = Config.Atual.Impressora;
            InfoImpressora info = null;
            foreach (InfoImpressora i in usb) if (string.Equals(i.Nome, escolhida, StringComparison.OrdinalIgnoreCase)) info = i;
            if (info == null && usb.Count > 0) info = usb[0];
            if (info != null) info = Impressora.Ler(info.Nome) ?? info;

            Cor cor; string texto; bool bloq, desc;
            Impressora.Classificar(info, out cor, out texto, out bloq, out desc);
            string preso = problemaTrabalho;
            if (preso != null && !bloq)
            {
                cor = Cor.Vermelho; texto = preso; bloq = true; desc = preso == "Desconectada";
            }

            lock (Estado.Trava)
            {
                bool imprimindo = Estado.Imprimindo;
                if (imprimindo && !bloq) { cor = Cor.Azul; texto = "Imprimindo"; }
                string modelo = info == null ? "Nenhuma impressora USB encontrada" : (info.Driver.Length > 0 ? info.Driver : info.Nome);
                string nome = info == null ? "" : info.Nome;
                bool mudou = Estado.Cor != cor || Estado.Texto != texto || Estado.Bloqueada != bloq || Estado.Desconectada != desc
                             || Estado.Modelo != modelo || Estado.Impressora != nome || string.Join("|", Estado.ImpressorasUsb) != string.Join("|", nomes);
                if (mudou && Estado.Texto != texto) Log.Info("Impressora: " + texto + (nome.Length > 0 ? " (" + nome + ")" : ""));
                Estado.Cor = cor; Estado.Texto = texto; Estado.Bloqueada = bloq; Estado.Desconectada = desc;
                Estado.Modelo = modelo; Estado.Impressora = nome; Estado.ImpressorasUsb = nomes;
                if (mudou) Estado.Versao++;
            }
        }

        static volatile string problemaTrabalho;

        // Um trabalho preso no spooler mostra o problema mesmo se a impressora diz "pronta"
        public static void ProblemaNoTrabalho(string problema)
        {
            if (problemaTrabalho == problema) return;
            problemaTrabalho = problema;
            if (problema != null) Log.Info("Etiqueta presa no Windows: " + problema);
            try { Atualizar(); } catch { }
        }
    }

    public static class Fila
    {
        public const string PrefixoDocumento = "Impressora SPX ";
        static readonly object trava = new object();
        static readonly AutoResetEvent chegou = new AutoResetEvent(false);
        static int sequencia;
        static Thread fio;

        public static void Iniciar()
        {
            AtualizarEstado();
            fio = new Thread(Trabalhar);
            fio.IsBackground = true;
            fio.Name = "Fila de impressão";
            fio.Start();
        }

        static string NovoId()
        {
            int n = Interlocked.Increment(ref sequencia);
            return DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + n.ToString("0000");
        }

        public static string Adicionar(byte[] pdf, Dictionary<string, string> campos)
        {
            Trabalho t = new Trabalho();
            t.Id = NovoId();
            t.Chegada = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            t.Largura = Numero.Real(Campo(campos, "width"), 0);
            t.Altura = Numero.Real(Campo(campos, "height"), 0);
            t.Inicio = Numero.Inteiro(Campo(campos, "begin_page"), 1);
            t.Fim = Numero.Inteiro(Campo(campos, "end_page"), 0);
            t.Copias = Math.Max(1, Math.Min(50, Numero.Inteiro(Campo(campos, "repeat_times"), 1)));
            t.Orientacao = Numero.Inteiro(Campo(campos, "orientation"), 0);
            t.Escala = Numero.Inteiro(Campo(campos, "scale"), 100);
            t.Tamanho = pdf.Length;
            Gravar(t, pdf);
            // guarda para "Reimprimir última"
            try
            {
                File.WriteAllBytes(Path.Combine(Pastas.Etiquetas, "ultima.pdf"), pdf);
                File.WriteAllText(Path.Combine(Pastas.Etiquetas, "ultima.json"), Json.Escrever(t), Encoding.UTF8);
            }
            catch { }
            Log.Info("Etiqueta recebida do SPX: " + t.Id + " (" + Medida(t) + ", " + pdf.Length + " bytes, " + t.Copias + " cópia(s))");
            return t.Id;
        }

        static string Campo(Dictionary<string, string> c, string nome)
        {
            string v;
            if (c != null && c.TryGetValue(nome, out v)) return v;
            return null;
        }

        static void Gravar(Trabalho t, byte[] pdf)
        {
            lock (trava)
            {
                if (pdf != null) File.WriteAllBytes(Path.Combine(Pastas.Fila, t.Id + ".pdf"), pdf);
                // o .json é gravado por último: só com ele o trabalho conta como "na fila"
                string tmp = Path.Combine(Pastas.Fila, t.Id + ".tmp");
                File.WriteAllText(tmp, Json.Escrever(t), Encoding.UTF8);
                File.Move(tmp, Path.Combine(Pastas.Fila, t.Id + ".json"));
            }
            AtualizarEstado();
            chegou.Set();
        }

        public static void AdicionarTeste()
        {
            Trabalho t = new Trabalho();
            t.Id = NovoId();
            t.Chegada = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            t.Largura = 70; t.Altura = 40; t.Teste = true;
            Gravar(t, null);
            Log.Info("Etiqueta de teste pedida.");
        }

        public static bool ReimprimirUltima()
        {
            string p = Path.Combine(Pastas.Etiquetas, "ultima.pdf"), j = Path.Combine(Pastas.Etiquetas, "ultima.json");
            if (!File.Exists(p) || !File.Exists(j)) return false;
            Trabalho t = Json.Ler<Trabalho>(File.ReadAllText(j, Encoding.UTF8));
            byte[] pdf = File.ReadAllBytes(p);
            t.Id = NovoId();
            t.Chegada = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            t.Teste = false;
            Gravar(t, pdf);
            Log.Info("Reimprimir última: " + t.Id);
            return true;
        }

        public static List<Trabalho> Listar()
        {
            List<Trabalho> lista = new List<Trabalho>();
            string[] arqs;
            lock (trava) arqs = Directory.GetFiles(Pastas.Fila, "*.json");
            Array.Sort(arqs, StringComparer.OrdinalIgnoreCase);
            foreach (string a in arqs)
            {
                try
                {
                    Trabalho t = Json.Ler<Trabalho>(File.ReadAllText(a, Encoding.UTF8));
                    if (t != null && !string.IsNullOrEmpty(t.Id)) lista.Add(t);
                }
                catch (Exception ex)
                {
                    Log.Info("Arquivo da fila estragado, separado: " + Path.GetFileName(a) + " (" + ex.Message + ")");
                    try { File.Move(a, a + ".estragado"); } catch { }
                }
            }
            return lista;
        }

        public static string Medida(Trabalho t)
        {
            if (t.Teste) return "teste 70 x 40";
            if (t.Largura > 0 && t.Altura > 0) return Math.Round(t.Largura) + " x " + Math.Round(t.Altura);
            return "tamanho do PDF";
        }

        public static void AtualizarEstado()
        {
            List<Trabalho> lista = Listar();
            List<ItemFila> itens = new List<ItemFila>();
            foreach (Trabalho t in lista)
            {
                ItemFila i = new ItemFila();
                i.Id = t.Id;
                DateTime c;
                i.Chegada = DateTime.TryParse(t.Chegada, out c) ? c : DateTime.Now;
                i.Tamanho = t.Tamanho;
                i.Medida = Medida(t);
                i.Teste = t.Teste;
                itens.Add(i);
            }
            lock (Estado.Trava)
            {
                bool mudou = itens.Count != Estado.Fila.Count;
                for (int k = 0; !mudou && k < itens.Count; k++) mudou = itens[k].Id != Estado.Fila[k].Id;
                Estado.Fila = itens;
                if (mudou) Estado.Versao++;
            }
        }

        static void Apagar(Trabalho t)
        {
            lock (trava)
            {
                try { File.Delete(Path.Combine(Pastas.Fila, t.Id + ".json")); } catch { }
                try { File.Delete(Path.Combine(Pastas.Fila, t.Id + ".pdf")); } catch { }
            }
            AtualizarEstado();
        }

        public static int Descartar()
        {
            List<Trabalho> lista = Listar();
            foreach (Trabalho t in lista) Apagar(t);
            string imp;
            lock (Estado.Trava) imp = Estado.Impressora;
            try { if (imp.Length > 0) Impressora.CancelarTrabalhos(imp, PrefixoDocumento); } catch { }
            Log.Info("Fila descartada pela pessoa: " + lista.Count + " etiqueta(s).");
            Monitor.Acordar.Set();
            return lista.Count;
        }

        static void Trabalhar()
        {
            while (true)
            {
                try
                {
                    List<Trabalho> lista = Listar();
                    AtualizarEstado();
                    if (lista.Count == 0) { chegou.WaitOne(2000); continue; }

                    string imp; bool bloq;
                    lock (Estado.Trava) { imp = Estado.Impressora; bloq = Estado.Bloqueada; }
                    if (imp.Length == 0 || bloq)
                    {
                        // Espera a impressora voltar; o spooler pode ter algo nosso preso, então confere
                        if (imp.Length > 0) VerTrabalhoPreso(imp);
                        chegou.WaitOne(2000);
                        continue;
                    }

                    Trabalho t = lista[0];
                    if (ImprimirUm(t, imp))
                    {
                        Apagar(t);
                        if (!t.Teste) Estado.ContarUma();
                    }
                }
                catch (Exception ex)
                {
                    Log.Info("Fila: " + ex.Message);
                    Estado.Aviso("impressao", "A última tentativa de imprimir falhou: " + ex.Message + ". O programa tenta de novo sozinho.");
                    Thread.Sleep(5000);
                }
            }
        }

        static void VerTrabalhoPreso(string imp)
        {
            string achado = null;
            foreach (TrabalhoSpooler j in Impressora.Trabalhos(imp))
            {
                if (!j.Documento.StartsWith(PrefixoDocumento)) continue;
                string p = Impressora.ProblemaDoTrabalho(j.Status);
                if (p != null) { achado = p; break; }
            }
            Monitor.ProblemaNoTrabalho(achado);
        }

        // true = saiu (ou a etiqueta não tem conserto e foi separada)
        static bool ImprimirUm(Trabalho t, string imp)
        {
            string documento = PrefixoDocumento + t.Id;
            bool jaNoSpooler = false;
            foreach (TrabalhoSpooler j in Impressora.Trabalhos(imp))
                if (j.Documento == documento) jaNoSpooler = true;   // o programa fechou no meio da última vez: não manda de novo

            if (!jaNoSpooler)
            {
                int dpi = Config.Atual.Dpi > 0 ? Config.Atual.Dpi : Impressora.DpiDoDriver(imp);
                List<Bitmap> paginas = new List<Bitmap>();
                double L = t.Largura, A = t.Altura;
                try
                {
                    if (t.Teste)
                    {
                        paginas.Add(Impressora.EtiquetaTeste(dpi));
                    }
                    else
                    {
                        byte[] pdf;
                        try
                        {
                            pdf = File.ReadAllBytes(Path.Combine(Pastas.Fila, t.Id + ".pdf"));
                            paginas = Pdf.Renderizar(pdf, t.Inicio, t.Fim, L, A, dpi);
                        }
                        catch (Exception ex)
                        {
                            Separar(t, ex.Message);
                            return true;
                        }
                    }
                    for (int k = 0; k < paginas.Count; k++)
                        paginas[k] = Pdf.Acabamento(paginas[k], Config.Atual.Rotacao, Config.Atual.Limiar);
                    if (L <= 0 || A <= 0) { L = paginas[0].Width / (double)dpi * 25.4; A = paginas[0].Height / (double)dpi * 25.4; }
                    if (Config.Atual.Rotacao % 180 != 0) { double tmp = L; L = A; A = tmp; }
                    if (!t.Teste) Miniatura(paginas[0]);

                    List<Bitmap> copias = new List<Bitmap>();
                    for (int c = 0; c < Math.Max(1, t.Copias); c++) copias.AddRange(paginas);

                    lock (Estado.Trava) { Estado.Imprimindo = true; Estado.Versao++; }
                    Monitor.Acordar.Set();
                    Impressora.Imprimir(imp, copias, L, A, documento);
                    Log.Info("Enviada para " + imp + ": " + t.Id + " (" + Fila.Medida(t) + ", " + copias.Count + " página(s), " + dpi + " dpi)");
                    Estado.TirarAviso("impressao");
                }
                finally
                {
                    foreach (Bitmap b in paginas) b.Dispose();
                }
            }

            // Espera o spooler entregar à impressora. Se ela parar (sem papel...), a etiqueta continua na fila.
            try
            {
                DateTime inicio = DateTime.Now;
                while (true)
                {
                    TrabalhoSpooler meu = null;
                    foreach (TrabalhoSpooler j in Impressora.Trabalhos(imp)) if (j.Documento == documento) meu = j;
                    if (meu == null) { Monitor.ProblemaNoTrabalho(null); return true; }
                    string problema = Impressora.ProblemaDoTrabalho(meu.Status);
                    Monitor.ProblemaNoTrabalho(problema);
                    if (problema != null) inicio = DateTime.Now;
                    else if ((DateTime.Now - inicio).TotalSeconds > 180)
                    {
                        Log.Info("O spooler ainda segura " + t.Id + " depois de 3 minutos sem erro; considerada impressa.");
                        return true;
                    }
                    Thread.Sleep(500);
                }
            }
            finally
            {
                lock (Estado.Trava) { Estado.Imprimindo = false; Estado.Versao++; }
                Monitor.Acordar.Set();
            }
        }

        // PDF que não abre não pode travar a fila: vai para a conversa do dia com "-com-erro"
        static void Separar(Trabalho t, string motivo)
        {
            Log.Info("Etiqueta " + t.Id + " não pôde ser lida e foi separada: " + motivo);
            Estado.Aviso("separada", "Uma etiqueta que chegou às " + t.Chegada.Substring(Math.Max(0, t.Chegada.Length - 8)) + " não pôde ser lida e foi separada (" + motivo + "). Imprima de novo pelo SPX.");
            try
            {
                string dest = Path.Combine(Pastas.ConversaHoje(), t.Id + "-com-erro.pdf");
                File.Copy(Path.Combine(Pastas.Fila, t.Id + ".pdf"), dest, true);
            }
            catch { }
            Apagar(t);
        }

        static void Miniatura(Bitmap b)
        {
            try
            {
                b.Save(Path.Combine(Pastas.Etiquetas, "ultima.png"), ImageFormat.Png);
                Estado.Mudou();
            }
            catch { }
        }
    }
}

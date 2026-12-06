// Impressora SPX: pastas, diário (log.txt), configuração e estado compartilhado entre servidor, fila e janela.
// Escrito para o compilador C# 5 que vem no .NET Framework do Windows (sem $"", sem ?. e sem nameof).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ImpressoraSpx
{
    public static class Pastas
    {
        public static string App;
        public static string Dados;
        public static string Conversa;
        public static string Fila;
        public static string Etiquetas;

        public static void Iniciar(string pastaApp)
        {
            App = pastaApp;
            Dados = Environment.GetEnvironmentVariable("IMPRESSORA_SPX_DADOS");
            if (string.IsNullOrEmpty(Dados))
                Dados = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ImpressoraSPX");
            Conversa = Path.Combine(Dados, "conversa");
            Fila = Path.Combine(Dados, "fila");
            Etiquetas = Path.Combine(Dados, "etiquetas");
            Directory.CreateDirectory(Dados);
            Directory.CreateDirectory(Conversa);
            Directory.CreateDirectory(Fila);
            Directory.CreateDirectory(Etiquetas);
        }

        public static string ConversaHoje()
        {
            string p = Path.Combine(Conversa, DateTime.Now.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(p);
            return p;
        }

        // Guarda conversa\ e etiquetas\ por 7 dias
        public static void Limpar()
        {
            DateTime limite = DateTime.Today.AddDays(-7);
            try
            {
                foreach (string d in Directory.GetDirectories(Conversa))
                {
                    DateTime dia;
                    if (DateTime.TryParseExact(Path.GetFileName(d), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dia) && dia < limite)
                    {
                        try { Directory.Delete(d, true); } catch { }
                    }
                }
                foreach (string f in Directory.GetFiles(Etiquetas))
                {
                    if (File.GetLastWriteTime(f) < limite) { try { File.Delete(f); } catch { } }
                }
            }
            catch (Exception ex) { Log.Info("Limpeza dos registros falhou: " + ex.Message); }
        }

        public static void GravarErro(string texto)
        {
            try { File.WriteAllText(Path.Combine(Dados, "erro.txt"), texto, new UTF8Encoding(true)); } catch { }
        }

        public static void ApagarErro()
        {
            try { File.Delete(Path.Combine(Dados, "erro.txt")); } catch { }
        }
    }

    public static class Log
    {
        static readonly object trava = new object();

        public static void Info(string texto)
        {
            try
            {
                lock (trava)
                {
                    string arq = Path.Combine(Pastas.Dados, "log.txt");
                    FileInfo fi = new FileInfo(arq);
                    if (fi.Exists && fi.Length > 5 * 1024 * 1024)
                    {
                        string velho = Path.Combine(Pastas.Dados, "log-anterior.txt");
                        try { File.Delete(velho); } catch { }
                        try { File.Move(arq, velho); } catch { }
                    }
                    File.AppendAllText(arq, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + texto + "\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    public static class Json
    {
        static JavaScriptSerializer Novo()
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            return js;
        }

        public static object Ler(string texto) { return Novo().DeserializeObject(texto); }
        public static T Ler<T>(string texto) { return Novo().Deserialize<T>(texto); }
        public static string Escrever(object o) { return Novo().Serialize(o); }
    }

    public static class Numero
    {
        public static double Real(string s, double padrao)
        {
            double v;
            if (s != null && double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return padrao;
        }

        public static int Inteiro(string s, int padrao)
        {
            double v = Real(s, double.NaN);
            if (double.IsNaN(v)) return padrao;
            return (int)Math.Round(v);
        }
    }

    // config.json: ajustes que a pessoa pode mexer
    public class Config
    {
        public string Impressora { get; set; }      // impressora escolhida (quando há mais de uma USB)
        public int Dpi { get; set; }                // 0 = perguntar ao driver (a L42 Pro é 203)
        public int Rotacao { get; set; }            // 0, 90, 180 ou 270: gira a etiqueta antes de imprimir
        public int Limiar { get; set; }             // 1 a 254: abaixo disso o ponto vira preto (código de barras nítido); 0 = tons de cinza
        public double DeslocarXmm { get; set; }     // ajuste fino da posição na etiqueta
        public double DeslocarYmm { get; set; }
        public string Linguagem { get; set; }       // PPLB (padrão), PPLZ ou IMAGEM (desenho pelo driver: só com driver da Elgin instalado)
        public double EspacoMm { get; set; }        // espaço entre uma etiqueta e outra no rolo (PPLB); -1 = usa o que a impressora tem guardado
        public bool LerEstadoUsb { get; set; }      // false = não confia no aviso "sem papel" que vem pelo cabo USB

        public Config()
        {
            Impressora = "";
            Dpi = 0;
            Rotacao = 0;
            Limiar = 160;
            Linguagem = "PPLB";
            EspacoMm = 3;
            LerEstadoUsb = true;
        }

        static readonly object trava = new object();
        static Config atual = new Config();

        public static Config Atual { get { lock (trava) return atual; } }

        static string Arquivo { get { return Path.Combine(Pastas.Dados, "config.json"); } }

        public static void Carregar()
        {
            lock (trava)
            {
                try
                {
                    if (File.Exists(Arquivo))
                    {
                        Config c = Json.Ler<Config>(File.ReadAllText(Arquivo, Encoding.UTF8));
                        if (c != null)
                        {
                            atual = c;
                            atual.Linguagem = Comandos.Normalizar(atual.Linguagem);
                            Salvar();   // grava os ajustes novos que o arquivo antigo não tinha
                            return;
                        }
                    }
                }
                catch (Exception ex) { Log.Info("config.json com erro, usando o padrão: " + ex.Message); }
                atual = new Config();
                Salvar();
            }
        }

        public static void Salvar()
        {
            lock (trava)
            {
                try
                {
                    Config c = atual;
                    StringBuilder sb = new StringBuilder();
                    sb.Append("{\r\n");
                    sb.Append("  \"Impressora\": ").Append(Json.Escrever(c.Impressora ?? "")).Append(",\r\n");
                    sb.Append("  \"Dpi\": ").Append(c.Dpi.ToString(CultureInfo.InvariantCulture)).Append(",\r\n");
                    sb.Append("  \"Rotacao\": ").Append(c.Rotacao.ToString(CultureInfo.InvariantCulture)).Append(",\r\n");
                    sb.Append("  \"Limiar\": ").Append(c.Limiar.ToString(CultureInfo.InvariantCulture)).Append(",\r\n");
                    sb.Append("  \"DeslocarXmm\": ").Append(c.DeslocarXmm.ToString(CultureInfo.InvariantCulture)).Append(",\r\n");
                    sb.Append("  \"DeslocarYmm\": ").Append(c.DeslocarYmm.ToString(CultureInfo.InvariantCulture)).Append(",\r\n");
                    sb.Append("  \"Linguagem\": ").Append(Json.Escrever(Comandos.Normalizar(c.Linguagem))).Append(",\r\n");
                    sb.Append("  \"EspacoMm\": ").Append(c.EspacoMm.ToString(CultureInfo.InvariantCulture)).Append(",\r\n");
                    sb.Append("  \"LerEstadoUsb\": ").Append(c.LerEstadoUsb ? "true" : "false").Append("\r\n");
                    sb.Append("}\r\n");
                    File.WriteAllText(Arquivo, sb.ToString(), new UTF8Encoding(false));
                }
                catch (Exception ex) { Log.Info("Não consegui salvar config.json: " + ex.Message); }
            }
        }

        public static void TrocarImpressora(string nome)
        {
            lock (trava) { atual.Impressora = nome ?? ""; Salvar(); }
        }

        public static void TrocarLinguagem(string linguagem)
        {
            lock (trava) { atual.Linguagem = Comandos.Normalizar(linguagem); Salvar(); }
        }
    }

    public enum Cor { Cinza, Verde, Azul, Vermelho }

    public class ItemFila
    {
        public string Id;
        public DateTime Chegada;
        public long Tamanho;
        public string Medida;
        public bool Teste;
    }

    // Estado que a janela mostra. Quem escreve: Monitor (impressora), Fila, Servidor, Respostas.
    public static class Estado
    {
        public static readonly object Trava = new object();

        public static Cor Cor = Cor.Cinza;
        public static string Texto = "Procurando a impressora...";
        public static string Modelo = "";
        public static string Impressora = "";
        public static bool Bloqueada;            // não consegue imprimir agora (sem papel, tampa, pausada, erro, desconectada)
        public static bool Desconectada;
        public static bool Imprimindo;
        public static List<string> ImpressorasUsb = new List<string>();
        public static List<ItemFila> Fila = new List<ItemFila>();
        public static DateTime SpxUltimo = DateTime.MinValue;
        public static string HojeData = "";
        public static int Hoje;
        public static Dictionary<string, string> Avisos = new Dictionary<string, string>();
        public static int Versao;

        public static void Mudou() { lock (Trava) Versao++; }

        public static void Aviso(string chave, string texto)
        {
            lock (Trava)
            {
                string velho;
                if (Avisos.TryGetValue(chave, out velho) && velho == texto) return;
                Avisos[chave] = texto;
                Versao++;
            }
        }

        public static void TirarAviso(string chave)
        {
            lock (Trava) { if (Avisos.Remove(chave)) Versao++; }
        }

        public static void SpxConversou()
        {
            lock (Trava) { SpxUltimo = DateTime.Now; Versao++; }
        }

        static string ArquivoContagem { get { return Path.Combine(Pastas.Dados, "contagem.json"); } }

        public static void CarregarContagem()
        {
            lock (Trava)
            {
                HojeData = DateTime.Today.ToString("yyyy-MM-dd");
                Hoje = 0;
                try
                {
                    if (File.Exists(ArquivoContagem))
                    {
                        Dictionary<string, object> d = Json.Ler(File.ReadAllText(ArquivoContagem)) as Dictionary<string, object>;
                        if (d != null && d.ContainsKey("data") && Convert.ToString(d["data"]) == HojeData && d.ContainsKey("qtd"))
                            Hoje = Convert.ToInt32(d["qtd"]);
                    }
                }
                catch { }
            }
        }

        public static void ContarUma()
        {
            lock (Trava)
            {
                string hoje = DateTime.Today.ToString("yyyy-MM-dd");
                if (hoje != HojeData) { HojeData = hoje; Hoje = 0; }
                Hoje++;
                Versao++;
                try { File.WriteAllText(ArquivoContagem, "{\"data\":\"" + HojeData + "\",\"qtd\":" + Hoje + "}"); } catch { }
            }
        }

        // Virada do dia: zera a contagem e limpa registros velhos
        public static void ConferirDia()
        {
            bool virou;
            lock (Trava) virou = DateTime.Today.ToString("yyyy-MM-dd") != HojeData;
            if (virou)
            {
                lock (Trava) { HojeData = DateTime.Today.ToString("yyyy-MM-dd"); Hoje = 0; Versao++; }
                Pastas.Limpar();
            }
        }
    }
}

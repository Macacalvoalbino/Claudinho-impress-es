// respostas.json: o que responder ao SPX em cada endereço.
// Formato: { "/caminho": {json da resposta}, "POST /caminho": {...}, "*": {resposta para endereço desconhecido} }
// Se o arquivo tiver erro, continua com as respostas de antes e avisa na janela.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ImpressoraSpx
{
    public static class Respostas
    {
        public const string Padrao =
            "{\r\n" +
            "  \"*\": {\"retcode\": 0},\r\n" +
            "  \"/api/v2/print_pdf_file\": {\"retcode\": 0},\r\n" +
            "  \"/api/v1/print_pdf_file\": {\"retcode\": 0}\r\n" +
            "}\r\n";

        static readonly object trava = new object();
        static Dictionary<string, string> mapa = new Dictionary<string, string>();
        static DateTime lidoEm = DateTime.MinValue;
        static DateTime conferidoEm = DateTime.MinValue;

        static string Arquivo { get { return Path.Combine(Pastas.Dados, "respostas.json"); } }

        public static void Iniciar()
        {
            if (!File.Exists(Arquivo))
            {
                try { File.WriteAllText(Arquivo, Padrao, new UTF8Encoding(false)); } catch { }
            }
            // Começa com as respostas originais; se o arquivo estiver bom, ele vale
            string erro;
            Dictionary<string, string> m = Interpretar(Padrao, out erro);
            lock (trava) mapa = m;
            Conferir(true);
        }

        public static void Conferir() { Conferir(false); }

        static void Conferir(bool forcar)
        {
            lock (trava)
            {
                if (!forcar && (DateTime.Now - conferidoEm).TotalSeconds < 1) return;
                conferidoEm = DateTime.Now;
                DateTime m;
                try
                {
                    if (!File.Exists(Arquivo)) return;    // apagado com o programa aberto: segue com o que tem
                    m = File.GetLastWriteTimeUtc(Arquivo);
                }
                catch { return; }
                if (!forcar && m == lidoEm) return;
                lidoEm = m;
                string texto;
                try { texto = File.ReadAllText(Arquivo, Encoding.UTF8); }
                catch (Exception ex) { Estado.Aviso("respostas", "O arquivo respostas.json tem um erro: não consegui ler (" + ex.Message + ")"); return; }
                string erro;
                Dictionary<string, string> novo = Interpretar(texto, out erro);
                if (novo == null)
                {
                    Estado.Aviso("respostas", "O arquivo respostas.json tem um erro: " + erro);
                    Log.Info("respostas.json com erro (mantidas as respostas de antes): " + erro);
                    return;
                }
                mapa = novo;
                Estado.TirarAviso("respostas");
                Log.Info("respostas.json lido: " + novo.Count + " endereços.");
            }
        }

        static Dictionary<string, string> Interpretar(string texto, out string erro)
        {
            erro = null;
            object raiz;
            try { raiz = Json.Ler(texto); }
            catch (Exception ex) { erro = ex.Message; return null; }
            Dictionary<string, object> d = raiz as Dictionary<string, object>;
            if (d == null) { erro = "o arquivo precisa começar com { e terminar com }"; return null; }
            Dictionary<string, string> m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, object> kv in d)
                m[Chave(kv.Key)] = Json.Escrever(kv.Value);
            return m;
        }

        static string Chave(string k)
        {
            k = (k ?? "").Trim();
            int esp = k.IndexOf(' ');
            if (esp > 0) return k.Substring(0, esp).ToUpperInvariant() + " " + Caminho(k.Substring(esp + 1));
            if (k == "*") return k;
            return Caminho(k);
        }

        static string Caminho(string c)
        {
            c = (c ?? "").Trim();
            int q = c.IndexOf('?');
            if (q >= 0) c = c.Substring(0, q);
            if (c.Length > 1 && c.EndsWith("/")) c = c.TrimEnd('/');
            if (!c.StartsWith("/")) c = "/" + c;
            return c.ToLowerInvariant();
        }

        public static bool Conhece(string metodo, string caminho)
        {
            string c = Caminho(caminho);
            lock (trava) return mapa.ContainsKey(metodo.ToUpperInvariant() + " " + c) || mapa.ContainsKey(c);
        }

        public static string Para(string metodo, string caminho)
        {
            string c = Caminho(caminho);
            string r;
            lock (trava)
            {
                if (mapa.TryGetValue(metodo.ToUpperInvariant() + " " + c, out r)) return r;
                if (mapa.TryGetValue(c, out r)) return r;
                if (mapa.TryGetValue("*", out r)) return r;
            }
            return "{\"retcode\":0}";
        }
    }
}

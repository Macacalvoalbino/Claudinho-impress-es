// O que fazer com cada pedido do SPX, e o registro da "conversa" (pasta conversa\<dia>).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ImpressoraSpx
{
    public static class Rotas
    {
        public static Resposta Atender(Pedido p)
        {
            // Pré-consulta do Chrome (CORS / rede local): só diz "pode"
            if (p.Metodo == "OPTIONS")
            {
                Resposta pre = new Resposta();
                pre.Status = 204;
                pre.Tipo = "text/plain";
                return pre;
            }

            Respostas.Conferir();
            string caminho = p.Caminho.ToLowerInvariant();

            // Página para conferir no navegador que o programa está no ar (e aceitar o certificado)
            if (p.Metodo == "GET" && (caminho == "/" || caminho == "/status.html"))
            {
                string aceita = p.H("Accept") ?? "";
                if (aceita.Contains("text/html"))
                {
                    Resposta pag = new Resposta();
                    pag.Tipo = "text/html; charset=utf-8";
                    string estado;
                    lock (Estado.Trava) estado = Estado.Texto + " · " + Estado.Modelo + " · fila: " + Estado.Fila.Count;
                    pag.Corpo = Encoding.UTF8.GetBytes("<!DOCTYPE html><meta charset=utf-8><title>Impressora SPX</title>" +
                        "<body style=\"font-family:Segoe UI,Arial;margin:40px\"><h1>Impressora SPX está funcionando</h1><p>" +
                        System.Net.WebUtility.HtmlEncode(estado) + "</p><p>Conexão: " + (p.Seguro ? "HTTPS" : "HTTP") + "</p></body>");
                    Gravar(p, null, null, pag.Status, "(página de status)");
                    return pag;
                }
            }

            Estado.SpxConversou();

            Dictionary<string, string> campos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            byte[] pdf = null;
            string id = null;
            if (caminho.Contains("print"))
            {
                pdf = Formulario.ExtrairPdf(p, campos);
                if (pdf != null) id = Fila.Adicionar(pdf, campos);
                else Log.Info("Pedido de impressão sem PDF: " + p.Metodo + " " + p.Alvo + " (" + p.Corpo.Length + " bytes). Veja a pasta conversa.");
            }
            else
            {
                Formulario.LerCampos(p, campos);
            }

            if (!Respostas.Conhece(p.Metodo, p.Caminho))
            {
                Estado.Aviso("novo", "O SPX pediu algo novo: " + p.Metodo + " " + p.Caminho + ". O programa respondeu \"tudo bem\" e guardou o pedido.");
                Log.Info("O SPX pediu algo novo: " + p.Metodo + " " + p.Alvo);
            }
            string json = Respostas.Para(p.Metodo, p.Caminho);
            Resposta r = Resposta.Json(json);
            Gravar(p, campos, pdf, r.Status, json + (id != null ? "   [na fila como " + id + "]" : ""));
            return r;
        }

        static readonly object trava = new object();

        // Cada pedido vira um .txt (e o PDF ao lado) em conversa\<dia>
        static void Gravar(Pedido p, Dictionary<string, string> campos, byte[] pdf, int status, string resposta)
        {
            try
            {
                int n = Servidor.ProximoNumero();
                string nome = DateTime.Now.ToString("HHmmss-fff") + "-" + n.ToString("0000") + "-" + p.Metodo + "-" + Limpo(p.Caminho);
                string pasta = Pastas.ConversaHoje();
                StringBuilder sb = new StringBuilder();
                sb.Append("Quando:   ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("\r\n");
                sb.Append("Conexão:  ").Append(p.Seguro ? "HTTPS" : "HTTP").Append(" de ").Append(p.Remoto).Append("\r\n");
                sb.Append("Pedido:   ").Append(p.Metodo).Append(' ').Append(p.Alvo).Append(' ').Append(p.Versao).Append("\r\n\r\n");
                sb.Append("Cabeçalhos:\r\n");
                foreach (KeyValuePair<string, string> h in p.Cabecalhos)
                {
                    bool segredo = h.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase) || h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase);
                    sb.Append("  ").Append(h.Key).Append(": ").Append(segredo ? "(oculto)" : h.Value).Append("\r\n");
                }
                if (campos != null && campos.Count > 0)
                {
                    sb.Append("\r\nCampos:\r\n");
                    foreach (KeyValuePair<string, string> c in campos) sb.Append("  ").Append(c.Key).Append(" = ").Append(c.Value).Append("\r\n");
                }
                if (pdf != null)
                {
                    File.WriteAllBytes(Path.Combine(pasta, nome + ".pdf"), pdf);
                    sb.Append("\r\nPDF: ").Append(nome).Append(".pdf (").Append(pdf.Length).Append(" bytes)\r\n");
                }
                else if (p.Corpo.Length > 0)
                {
                    string tipo = p.H("Content-Type") ?? "";
                    if (tipo.StartsWith("multipart", StringComparison.OrdinalIgnoreCase) || p.Corpo.Length > 8192)
                    {
                        File.WriteAllBytes(Path.Combine(pasta, nome + ".corpo"), p.Corpo);
                        sb.Append("\r\nCorpo: ").Append(nome).Append(".corpo (").Append(p.Corpo.Length).Append(" bytes)\r\n");
                    }
                    else sb.Append("\r\nCorpo:\r\n").Append(Encoding.UTF8.GetString(p.Corpo)).Append("\r\n");
                }
                sb.Append("\r\nResposta: ").Append(status).Append("\r\n").Append(resposta).Append("\r\n");
                lock (trava) File.WriteAllText(Path.Combine(pasta, nome + ".txt"), sb.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex) { Log.Info("Não consegui gravar a conversa: " + ex.Message); }
        }

        static string Limpo(string caminho)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char ch in caminho.Trim('/'))
                sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_');
            string s = sb.ToString();
            if (s.Length == 0) s = "raiz";
            return s.Length > 60 ? s.Substring(0, 60) : s;
        }
    }

    // Lê o corpo do pedido: multipart (o que o SPX usa), JSON, formulário simples ou PDF puro
    public static class Formulario
    {
        public static byte[] ExtrairPdf(Pedido p, Dictionary<string, string> campos)
        {
            string tipo = p.H("Content-Type") ?? "";
            byte[] corpo = p.Corpo;
            if (corpo.Length == 0) return null;
            bool multipart = tipo.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase);
            if (!multipart && ComecaComPdf(corpo, 0)) return corpo;

            if (multipart)
            {
                byte[] achado = null;
                foreach (Parte parte in Multipart(corpo, tipo))
                {
                    bool ehPdf = ComecaComPdf(parte.Dados, 0) || parte.Tipo.IndexOf("pdf", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (parte.Arquivo != null || ehPdf)
                    {
                        if (ehPdf && achado == null) achado = parte.Dados;
                        campos[parte.Nome] = "arquivo " + parte.Dados.Length + " bytes " + parte.Tipo + (parte.Arquivo != null ? " (" + parte.Arquivo + ")" : "");
                    }
                    else
                    {
                        string v = Encoding.UTF8.GetString(parte.Dados);
                        byte[] b64 = Base64Pdf(v);
                        if (b64 != null && achado == null) { achado = b64; campos[parte.Nome] = "PDF em base64, " + b64.Length + " bytes"; }
                        else campos[parte.Nome] = v.Length > 500 ? v.Substring(0, 500) + "..." : v;
                    }
                }
                return achado;
            }

            string texto = Encoding.UTF8.GetString(corpo);
            if (tipo.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0 || texto.TrimStart().StartsWith("{"))
            {
                try
                {
                    byte[] achado = null;
                    Achatar(Json.Ler(texto), "", campos, ref achado);
                    return achado;
                }
                catch { }
            }
            if (tipo.IndexOf("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                byte[] achado = null;
                foreach (string par in texto.Split('&'))
                {
                    int ig = par.IndexOf('=');
                    string k = Uri.UnescapeDataString((ig < 0 ? par : par.Substring(0, ig)).Replace('+', ' '));
                    string v = ig < 0 ? "" : Uri.UnescapeDataString(par.Substring(ig + 1).Replace('+', ' '));
                    byte[] b = Base64Pdf(v);
                    if (b != null && achado == null) { achado = b; campos[k] = "PDF em base64, " + b.Length + " bytes"; }
                    else campos[k] = v.Length > 500 ? v.Substring(0, 500) + "..." : v;
                }
                return achado;
            }
            return Base64Pdf(texto);
        }

        public static void LerCampos(Pedido p, Dictionary<string, string> campos)
        {
            try { ExtrairPdf(p, campos); } catch { }
            if (p.Consulta.Length > 0)
                foreach (string par in p.Consulta.Split('&'))
                {
                    int ig = par.IndexOf('=');
                    string k = Uri.UnescapeDataString(ig < 0 ? par : par.Substring(0, ig));
                    if (!campos.ContainsKey(k)) campos[k] = ig < 0 ? "" : Uri.UnescapeDataString(par.Substring(ig + 1));
                }
        }

        static void Achatar(object o, string prefixo, Dictionary<string, string> campos, ref byte[] achado)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d != null)
            {
                foreach (KeyValuePair<string, object> kv in d)
                {
                    string k = prefixo.Length > 0 ? prefixo + "." + kv.Key : kv.Key;
                    Achatar(kv.Value, k, campos, ref achado);
                }
                return;
            }
            object[] lista = o as object[];
            if (lista == null && o is System.Collections.ArrayList) lista = ((System.Collections.ArrayList)o).ToArray();
            if (lista != null)
            {
                for (int i = 0; i < lista.Length; i++) Achatar(lista[i], prefixo + "[" + i + "]", campos, ref achado);
                return;
            }
            string v = o == null ? "" : Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture);
            byte[] b = Base64Pdf(v);
            if (b != null && achado == null) { achado = b; campos[prefixo] = "PDF em base64, " + b.Length + " bytes"; return; }
            // "width" dentro de um objeto também vale como "width"
            string curto = prefixo.Contains(".") ? prefixo.Substring(prefixo.LastIndexOf('.') + 1) : prefixo;
            campos[prefixo] = v.Length > 500 ? v.Substring(0, 500) + "..." : v;
            if (curto != prefixo && !campos.ContainsKey(curto)) campos[curto] = v;
        }

        static byte[] Base64Pdf(string v)
        {
            if (v == null) return null;
            v = v.Trim();
            int virg = v.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
            if (v.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && virg > 0) v = v.Substring(virg + 7);
            if (!v.StartsWith("JVBER")) return null;    // "%PDF" em base64
            try
            {
                byte[] b = Convert.FromBase64String(v.Replace("\r", "").Replace("\n", "").Replace(' ', '+'));
                return ComecaComPdf(b, 0) ? b : null;
            }
            catch { return null; }
        }

        static bool ComecaComPdf(byte[] b, int i)
        {
            // aceita alguns bytes de lixo antes de %PDF (permitido pela especificação)
            for (int k = i; k < Math.Min(b.Length - 4, i + 1024); k++)
                if (b[k] == '%' && b[k + 1] == 'P' && b[k + 2] == 'D' && b[k + 3] == 'F') return true;
            return false;
        }

        public class Parte
        {
            public string Nome = "";
            public string Arquivo;
            public string Tipo = "";
            public byte[] Dados = new byte[0];
        }

        public static List<Parte> Multipart(byte[] corpo, string tipo)
        {
            List<Parte> partes = new List<Parte>();
            string fronteira = null;
            foreach (string pedaco in tipo.Split(';'))
            {
                string t = pedaco.Trim();
                if (t.StartsWith("boundary=", StringComparison.OrdinalIgnoreCase)) fronteira = t.Substring(9).Trim('"');
            }
            if (string.IsNullOrEmpty(fronteira)) return partes;
            byte[] delim = Encoding.ASCII.GetBytes("--" + fronteira);
            int pos = Achar(corpo, delim, 0);
            while (pos >= 0)
            {
                int inicio = pos + delim.Length;
                if (inicio + 1 < corpo.Length && corpo[inicio] == '-' && corpo[inicio + 1] == '-') break;   // fim
                if (inicio + 1 < corpo.Length && corpo[inicio] == '\r') inicio += 2;
                else if (inicio < corpo.Length && corpo[inicio] == '\n') inicio += 1;
                int prox = Achar(corpo, delim, inicio);
                if (prox < 0) break;
                int fimDados = prox;
                if (fimDados >= 2 && corpo[fimDados - 2] == '\r' && corpo[fimDados - 1] == '\n') fimDados -= 2;
                else if (fimDados >= 1 && corpo[fimDados - 1] == '\n') fimDados -= 1;

                int sep = Achar(corpo, new byte[] { 13, 10, 13, 10 }, inicio);
                int pulo = 4;
                if (sep < 0 || sep > prox) { sep = Achar(corpo, new byte[] { 10, 10 }, inicio); pulo = 2; }
                if (sep >= 0 && sep < prox)
                {
                    Parte parte = new Parte();
                    string cabs = Encoding.UTF8.GetString(corpo, inicio, sep - inicio);
                    foreach (string linha in cabs.Split('\n'))
                    {
                        string l = linha.Trim();
                        if (l.StartsWith("Content-Disposition:", StringComparison.OrdinalIgnoreCase))
                        {
                            parte.Nome = Atributo(l, "name") ?? "";
                            parte.Arquivo = Atributo(l, "filename");
                        }
                        else if (l.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase))
                            parte.Tipo = l.Substring(13).Trim();
                    }
                    int di = sep + pulo;
                    int tam = Math.Max(0, fimDados - di);
                    parte.Dados = new byte[tam];
                    Buffer.BlockCopy(corpo, di, parte.Dados, 0, tam);
                    partes.Add(parte);
                }
                pos = prox;
            }
            return partes;
        }

        static string Atributo(string linha, string nome)
        {
            foreach (string p in linha.Split(';'))
            {
                string t = p.Trim();
                if (t.StartsWith(nome + "=", StringComparison.OrdinalIgnoreCase))
                    return t.Substring(nome.Length + 1).Trim().Trim('"');
            }
            return null;
        }

        static int Achar(byte[] h, byte[] agulha, int de)
        {
            for (int i = de; i <= h.Length - agulha.Length; i++)
            {
                int k = 0;
                while (k < agulha.Length && h[i + k] == agulha[k]) k++;
                if (k == agulha.Length) return i;
            }
            return -1;
        }
    }
}

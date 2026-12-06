// Servidor local na porta 21317, no lugar do Turtle. O SPX (no Chrome) manda:
//   POST https://printproxy.wms.shopeemobile.com:21317/api/v2/print_pdf_file
//   multipart/form-data: begin_page, end_page, file (PDF), height, width (mm), orientation, repeat_times, scale
// e espera {"retcode": 0}. O nome printproxy.wms.shopeemobile.com aponta para 127.0.0.1.
// HTTP e HTTPS na mesma porta: o primeiro byte diz qual é (0x16 = início de conexão TLS).
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

namespace ImpressoraSpx
{
    public class Pedido
    {
        public string Metodo = "";
        public string Alvo = "";
        public string Caminho = "";
        public string Consulta = "";
        public string Versao = "HTTP/1.1";
        public Dictionary<string, string> Cabecalhos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] Corpo = new byte[0];
        public bool Seguro;
        public string Remoto = "";

        public string H(string nome)
        {
            string v;
            return Cabecalhos.TryGetValue(nome, out v) ? v : null;
        }
    }

    public class Resposta
    {
        public int Status = 200;
        public string Tipo = "application/json; charset=utf-8";
        public byte[] Corpo = new byte[0];

        public static Resposta Json(string json)
        {
            Resposta r = new Resposta();
            r.Corpo = Encoding.UTF8.GetBytes(json);
            return r;
        }
    }

    public static class Servidor
    {
        public const int Porta = 21317;
        const int CorpoMaximo = 64 * 1024 * 1024;
        static TcpListener v4, v6;
        static volatile bool parando;
        static int contador;

        // null = tudo certo; texto = motivo de não ter aberto
        public static string Iniciar()
        {
            try
            {
                v4 = new TcpListener(IPAddress.Loopback, Porta);
                v4.ExclusiveAddressUse = true;
                v4.Start();
            }
            catch (SocketException ex)
            {
                v4 = null;
                if (ex.SocketErrorCode == SocketError.AddressAlreadyInUse || ex.SocketErrorCode == SocketError.AccessDenied)
                    return MensagemPortaEmUso();
                return "Não consegui abrir a porta " + Porta + ": " + ex.Message;
            }
            try
            {
                v6 = new TcpListener(IPAddress.IPv6Loopback, Porta);
                v6.ExclusiveAddressUse = true;
                v6.Start();
            }
            catch { v6 = null; }   // sem IPv6: segue só com 127.0.0.1

            Comecar(v4);
            if (v6 != null) Comecar(v6);
            Log.Info("Servidor ouvindo em 127.0.0.1:" + Porta + (v6 != null ? " e [::1]:" + Porta : "") + (Https.Existe ? " (HTTP e HTTPS)" : " (só HTTP; HTTPS não ativado)"));
            return null;
        }

        public static string MensagemPortaEmUso()
        {
            return "A porta " + Porta + " está em uso por outro programa.\r\n" +
                   "Se o Turtle estiver aberto neste computador, feche o Turtle (inclusive perto do relógio) e abra a Impressora SPX de novo.";
        }

        // Para o --verificar: a porta está livre?
        public static bool PortaLivre()
        {
            TcpListener t = null;
            try
            {
                t = new TcpListener(IPAddress.Loopback, Porta);
                t.ExclusiveAddressUse = true;
                t.Start();
                return true;
            }
            catch { return false; }
            finally { if (t != null) try { t.Stop(); } catch { } }
        }

        public static void Parar()
        {
            parando = true;
            try { if (v4 != null) v4.Stop(); } catch { }
            try { if (v6 != null) v6.Stop(); } catch { }
        }

        static void Comecar(TcpListener l)
        {
            Thread t = new Thread(delegate()
            {
                while (!parando)
                {
                    try
                    {
                        TcpClient c = l.AcceptTcpClient();
                        ThreadPool.QueueUserWorkItem(Atender, c);
                    }
                    catch (Exception ex)
                    {
                        if (parando) return;
                        Log.Info("Servidor (aceitar): " + ex.Message);
                        Thread.Sleep(200);
                    }
                }
            });
            t.IsBackground = true;
            t.Name = "Servidor " + l.LocalEndpoint;
            t.Start();
        }

        static void Atender(object o)
        {
            TcpClient c = (TcpClient)o;
            string remoto = "";
            try
            {
                remoto = Convert.ToString(c.Client.RemoteEndPoint);
                c.ReceiveTimeout = 60000;
                c.SendTimeout = 60000;
                c.NoDelay = true;
                byte[] um = new byte[1];
                int n = c.Client.Receive(um, 0, 1, SocketFlags.Peek);
                if (n == 0) return;
                Stream fluxo = c.GetStream();
                bool seguro = um[0] == 0x16;
                if (seguro)
                {
                    X509Certificate2 cert = Https.Certificado();
                    if (cert == null)
                    {
                        Estado.Aviso("https", "O SPX tentou uma conexão segura (HTTPS). Clique em \"Ativar HTTPS\".");
                        Log.Info("O SPX tentou HTTPS, mas o HTTPS não está ativado.");
                        return;
                    }
                    SslStream ssl = new SslStream(fluxo, false);
                    try
                    {
                        ssl.AuthenticateAsServer(cert, false, SslProtocols.Tls12 | SslProtocols.Tls11 | SslProtocols.Tls, false);
                    }
                    catch (Exception ex)
                    {
                        Log.Info("HTTPS: a conexão segura não foi aceita pelo navegador (" + ex.Message + "). Se acontecer sempre, confira se o certificado foi confiado (botão Ativar HTTPS).");
                        if (!Https.Confiado())
                            Estado.Aviso("https", "O SPX tentou uma conexão segura (HTTPS), mas o certificado não está confiado. Clique em \"Ativar HTTPS\" e escolha Sim.");
                        return;
                    }
                    fluxo = ssl;
                }
                Conversar(fluxo, seguro, remoto);
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Log.Info("Servidor (" + remoto + "): " + ex.Message); }
            finally { try { c.Close(); } catch { } }
        }

        static void Conversar(Stream fluxo, bool seguro, string remoto)
        {
            Leitor leitor = new Leitor(fluxo);
            while (true)
            {
                Pedido p = leitor.LerPedido();
                if (p == null) return;
                p.Seguro = seguro;
                p.Remoto = remoto;
                Resposta r;
                try { r = Rotas.Atender(p); }
                catch (Exception ex)
                {
                    Log.Info("Erro ao atender " + p.Metodo + " " + p.Alvo + ": " + ex);
                    r = Resposta.Json("{\"retcode\":-1,\"message\":" + Json.Escrever(ex.Message) + "}");
                    r.Status = 500;
                }
                bool manter = !"close".Equals(p.H("Connection"), StringComparison.OrdinalIgnoreCase) && p.Versao != "HTTP/1.0";
                Escrever(fluxo, p, r, manter);
                if (!manter) return;
            }
        }

        static void Escrever(Stream fluxo, Pedido p, Resposta r, bool manter)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(r.Status).Append(' ').Append(Frase(r.Status)).Append("\r\n");
            sb.Append("Content-Type: ").Append(r.Tipo).Append("\r\n");
            sb.Append("Content-Length: ").Append(r.Corpo.Length).Append("\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("Connection: ").Append(manter ? "keep-alive" : "close").Append("\r\n");
            // CORS: o SPX chama de outro site (spx.shopee.com.br); o Chrome exige estas respostas
            string origem = p.H("Origin");
            if (!string.IsNullOrEmpty(origem))
            {
                sb.Append("Access-Control-Allow-Origin: ").Append(origem).Append("\r\n");
                sb.Append("Access-Control-Allow-Credentials: true\r\n");
                sb.Append("Vary: Origin\r\n");
            }
            else sb.Append("Access-Control-Allow-Origin: *\r\n");
            sb.Append("Access-Control-Allow-Methods: GET, POST, PUT, DELETE, OPTIONS\r\n");
            string pedidos = p.H("Access-Control-Request-Headers");
            sb.Append("Access-Control-Allow-Headers: ").Append(string.IsNullOrEmpty(pedidos) ? "Content-Type, Authorization, X-Requested-With" : pedidos).Append("\r\n");
            // Acesso à rede local / privada (o Chrome pergunta antes de um site falar com 127.0.0.1)
            sb.Append("Access-Control-Allow-Private-Network: true\r\n");
            sb.Append("Access-Control-Max-Age: 600\r\n");
            sb.Append("\r\n");
            byte[] cab = Encoding.ASCII.GetBytes(sb.ToString());
            fluxo.Write(cab, 0, cab.Length);
            if (r.Corpo.Length > 0 && p.Metodo != "HEAD") fluxo.Write(r.Corpo, 0, r.Corpo.Length);
            fluxo.Flush();
        }

        static string Frase(int s)
        {
            switch (s)
            {
                case 200: return "OK";
                case 204: return "No Content";
                case 400: return "Bad Request";
                case 404: return "Not Found";
                case 413: return "Payload Too Large";
                case 500: return "Internal Server Error";
                default: return "OK";
            }
        }

        public static int ProximoNumero() { return Interlocked.Increment(ref contador); }

        // Lê pedidos HTTP/1.1 de um fluxo (com keep-alive, Content-Length e chunked)
        class Leitor
        {
            readonly Stream s;
            readonly byte[] buf = new byte[16384];
            int ini, fim;

            public Leitor(Stream s) { this.s = s; }

            bool Encher()
            {
                if (ini > 0 && ini == fim) { ini = 0; fim = 0; }
                if (fim == buf.Length)
                {
                    if (ini == 0) return false;
                    Buffer.BlockCopy(buf, ini, buf, 0, fim - ini);
                    fim -= ini; ini = 0;
                }
                int n;
                try { n = s.Read(buf, fim, buf.Length - fim); }
                catch (IOException) { return false; }
                if (n <= 0) return false;
                fim += n;
                return true;
            }

            string LerLinha()
            {
                StringBuilder sb = new StringBuilder();
                while (true)
                {
                    for (int i = ini; i < fim; i++)
                    {
                        if (buf[i] == (byte)'\n')
                        {
                            sb.Append(Encoding.UTF8.GetString(buf, ini, i - ini));
                            ini = i + 1;
                            if (sb.Length > 0 && sb[sb.Length - 1] == '\r') sb.Length--;
                            return sb.ToString();
                        }
                    }
                    sb.Append(Encoding.UTF8.GetString(buf, ini, fim - ini));
                    ini = fim;
                    if (sb.Length > 65536) throw new IOException("cabeçalho grande demais");
                    if (!Encher()) return sb.Length > 0 ? sb.ToString() : null;
                }
            }

            byte[] LerBytes(int qtd)
            {
                byte[] r = new byte[qtd];
                int pos = 0;
                while (pos < qtd)
                {
                    if (ini == fim && !Encher()) throw new IOException("conexão fechada no meio do pedido");
                    int n = Math.Min(qtd - pos, fim - ini);
                    Buffer.BlockCopy(buf, ini, r, pos, n);
                    ini += n; pos += n;
                }
                return r;
            }

            public Pedido LerPedido()
            {
                string linha = LerLinha();
                while (linha != null && linha.Length == 0) linha = LerLinha();
                if (linha == null) return null;
                string[] partes = linha.Split(' ');
                if (partes.Length < 2) return null;
                Pedido p = new Pedido();
                p.Metodo = partes[0].ToUpperInvariant();
                p.Alvo = partes[1];
                if (partes.Length > 2) p.Versao = partes[2];
                string alvo = p.Alvo;
                if (alvo.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || alvo.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    int barra = alvo.IndexOf('/', alvo.IndexOf("//") + 2);
                    alvo = barra < 0 ? "/" : alvo.Substring(barra);
                }
                int q = alvo.IndexOf('?');
                p.Caminho = Uri.UnescapeDataString(q < 0 ? alvo : alvo.Substring(0, q));
                p.Consulta = q < 0 ? "" : alvo.Substring(q + 1);

                while (true)
                {
                    string h = LerLinha();
                    if (h == null) return null;
                    if (h.Length == 0) break;
                    int dp = h.IndexOf(':');
                    if (dp <= 0) continue;
                    string nome = h.Substring(0, dp).Trim(), valor = h.Substring(dp + 1).Trim();
                    string velho;
                    p.Cabecalhos[nome] = p.Cabecalhos.TryGetValue(nome, out velho) ? velho + ", " + valor : valor;
                }

                string te = p.H("Transfer-Encoding");
                if (te != null && te.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    MemoryStream ms = new MemoryStream();
                    while (true)
                    {
                        string tam = LerLinha();
                        if (tam == null) throw new IOException("conexão fechada no meio do pedido");
                        int sc = tam.IndexOf(';');
                        if (sc >= 0) tam = tam.Substring(0, sc);
                        int n = Convert.ToInt32(tam.Trim(), 16);
                        if (n == 0)
                        {
                            while (true) { string t = LerLinha(); if (t == null || t.Length == 0) break; }
                            break;
                        }
                        if (ms.Length + n > CorpoMaximo) throw new IOException("pedido grande demais");
                        byte[] pedaco = LerBytes(n);
                        ms.Write(pedaco, 0, n);
                        LerLinha();
                    }
                    p.Corpo = ms.ToArray();
                }
                else
                {
                    string cl = p.H("Content-Length");
                    long n;
                    if (cl != null && long.TryParse(cl.Trim(), out n) && n > 0)
                    {
                        if (n > CorpoMaximo) throw new IOException("pedido grande demais");
                        p.Corpo = LerBytes((int)n);
                    }
                }
                return p;
            }
        }
    }
}

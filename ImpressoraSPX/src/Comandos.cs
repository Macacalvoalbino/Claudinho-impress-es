// Transforma a imagem da etiqueta nos comandos da própria impressora (PPLB/EPL ou PPLZ/ZPL).
// Assim a etiqueta sai sem driver nenhum: os bytes vão direto para a porta USB.
// A Elgin L42 Pro reconhece sozinha a linguagem que chega (PPLA, PPLB/EPL, PPLZ/ZPL).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ImpressoraSpx
{
    public static class Comandos
    {
        public const string PPLB = "PPLB", PPLZ = "PPLZ", IMAGEM = "IMAGEM";

        // "pplb", "EPL", "zpl"... viram um dos nomes acima; desconhecido = PPLB
        public static string Normalizar(string linguagem)
        {
            string l = (linguagem ?? "").Trim().ToUpperInvariant();
            if (l == "PPLZ" || l == "ZPL") return PPLZ;
            if (l == "IMAGEM" || l == "DRIVER") return IMAGEM;
            return PPLB;
        }

        // Pontos pretos da imagem, uma linha por vez, 8 pontos por byte (bit mais alto = ponto da esquerda).
        // preto = 1. Pontos que passam da borda são cortados.
        public class Mapa
        {
            public int Largura, Altura, BytesLinha;
            public byte[] Bits;
        }

        public static Mapa Pontos(Bitmap origem, int limiar, int dx, int dy, int larguraEtiqueta, int alturaEtiqueta)
        {
            if (limiar <= 0 || limiar >= 255) limiar = 160;
            int w = Math.Max(8, larguraEtiqueta), h = Math.Max(1, alturaEtiqueta);
            Mapa m = new Mapa();
            m.Largura = w; m.Altura = h; m.BytesLinha = (w + 7) / 8;
            m.Bits = new byte[m.BytesLinha * h];

            Bitmap b = origem;
            bool copia = false;
            if (b.PixelFormat != PixelFormat.Format24bppRgb)
            {
                b = new Bitmap(origem.Width, origem.Height, PixelFormat.Format24bppRgb);
                using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.White); g.DrawImage(origem, 0, 0, origem.Width, origem.Height); }
                copia = true;
            }
            try
            {
                BitmapData bd = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                byte[] px;
                int stride = bd.Stride;
                try
                {
                    px = new byte[Math.Abs(stride) * b.Height];
                    Marshal.Copy(bd.Scan0, px, 0, px.Length);
                }
                finally { b.UnlockBits(bd); }
                stride = Math.Abs(stride);
                for (int y = 0; y < b.Height; y++)
                {
                    int ty = y + dy;
                    if (ty < 0 || ty >= h) continue;
                    int linha = y * stride;
                    for (int x = 0; x < b.Width; x++)
                    {
                        int tx = x + dx;
                        if (tx < 0 || tx >= w) continue;
                        int i = linha + x * 3;
                        int lum = (px[i] * 114 + px[i + 1] * 587 + px[i + 2] * 299) / 1000;
                        if (lum < limiar) m.Bits[ty * m.BytesLinha + (tx >> 3)] |= (byte)(0x80 >> (tx & 7));
                    }
                }
            }
            finally { if (copia) b.Dispose(); }
            return m;
        }

        static string N(int v) { return v.ToString(CultureInfo.InvariantCulture); }

        static void Texto(MemoryStream ms, string s)
        {
            byte[] b = Encoding.ASCII.GetBytes(s);
            ms.Write(b, 0, b.Length);
        }

        // Uma etiqueta em PPLB (o mesmo que EPL2).
        // No GW do EPL o bit 0 é ponto preto e o bit 1 é branco: por isso os bits vão invertidos.
        public static void EtiquetaPplb(MemoryStream ms, Mapa m, int copias, int espacoPontos)
        {
            Texto(ms, "\r\nN\r\n");
            Texto(ms, "q" + N(m.Largura) + "\r\n");
            if (espacoPontos >= 0) Texto(ms, "Q" + N(m.Altura) + "," + N(espacoPontos) + "\r\n");
            Texto(ms, "GW0,0," + N(m.BytesLinha) + "," + N(m.Altura) + ",");
            byte[] inv = new byte[m.Bits.Length];
            for (int i = 0; i < inv.Length; i++) inv[i] = (byte)~m.Bits[i];
            ms.Write(inv, 0, inv.Length);
            Texto(ms, "\r\nP" + N(Math.Max(1, copias)) + "\r\n");
        }

        // Uma etiqueta em PPLZ (o mesmo que ZPL). No ^GFA o bit 1 é ponto preto.
        public static void EtiquetaPplz(MemoryStream ms, Mapa m, int copias)
        {
            StringBuilder sb = new StringBuilder(m.Bits.Length * 2 + 200);
            sb.Append("^XA^PW").Append(N(m.Largura)).Append("^LL").Append(N(m.Altura)).Append("^LH0,0^FO0,0");
            sb.Append("^GFA,").Append(N(m.Bits.Length)).Append(',').Append(N(m.Bits.Length)).Append(',').Append(N(m.BytesLinha)).Append(',');
            const string hex = "0123456789ABCDEF";
            foreach (byte v in m.Bits) { sb.Append(hex[v >> 4]); sb.Append(hex[v & 15]); }
            sb.Append("^FS^PQ").Append(N(Math.Max(1, copias))).Append("^XZ\r\n");
            Texto(ms, sb.ToString());
        }

        // Monta o trabalho inteiro: cada página com suas cópias
        public static byte[] Montar(string linguagem, List<Bitmap> paginas, int copias, int larguraPontos, int alturaPontos,
                                    int limiar, int dx, int dy, int espacoPontos)
        {
            linguagem = Normalizar(linguagem);
            using (MemoryStream ms = new MemoryStream())
            {
                // uma página só: a impressora repete sozinha (P/^PQ). Várias: repete o jogo inteiro, na ordem.
                int voltas = paginas.Count == 1 ? 1 : Math.Max(1, copias);
                int cadaUma = paginas.Count == 1 ? Math.Max(1, copias) : 1;
                List<Mapa> mapas = new List<Mapa>();
                foreach (Bitmap p in paginas) mapas.Add(Pontos(p, limiar, dx, dy, larguraPontos, alturaPontos));
                for (int v = 0; v < voltas; v++)
                    foreach (Mapa m in mapas)
                    {
                        if (linguagem == PPLZ) EtiquetaPplz(ms, m, cadaUma);
                        else EtiquetaPplb(ms, m, cadaUma, espacoPontos);
                    }
                return ms.ToArray();
            }
        }
    }
}

// Transforma o PDF da etiqueta em imagem usando o leitor de PDF do próprio Windows 10/11 (Windows.Data.Pdf).
// É por isso que o iniciar.ps1 referencia os arquivos .winmd.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if !TESTE_LINUX
using Windows.Data.Pdf;
using Windows.Storage.Streams;
#endif

namespace ImpressoraSpx
{
    public static class Pdf
    {
        public static bool Disponivel(out string erro)
        {
            erro = null;
            try { Testar(); return true; }
            catch (Exception ex) { erro = ex.Message; return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Testar()
        {
#if !TESTE_LINUX
            InMemoryRandomAccessStream s = new InMemoryRandomAccessStream();
            s.Dispose();
            Type t = typeof(PdfDocument);
            GC.KeepAlive(t);
#endif
        }

        static Exception Desembrulhar(Exception ex)
        {
            AggregateException ag = ex as AggregateException;
            if (ag != null && ag.InnerException != null) return ag.InnerException;
            return ex;
        }

        // Devolve uma imagem por página, já no tamanho da etiqueta (mm) em pixels do DPI da impressora.
        // mmLargura/mmAltura <= 0: usa o tamanho da página do PDF.
        public static List<Bitmap> Renderizar(byte[] pdf, int inicio, int fim, double mmLargura, double mmAltura, int dpi)
        {
            try { return RenderizarWinRT(pdf, inicio, fim, mmLargura, mmAltura, dpi); }
            catch (Exception ex) { throw Desembrulhar(ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<Bitmap> RenderizarWinRT(byte[] pdf, int inicio, int fim, double mmLargura, double mmAltura, int dpi)
        {
#if TESTE_LINUX
            throw new NotSupportedException("só no Windows");
#else
            List<Bitmap> lista = new List<Bitmap>();
            using (InMemoryRandomAccessStream entrada = new InMemoryRandomAccessStream())
            {
                DataWriter dw = new DataWriter(entrada.GetOutputStreamAt(0));
                dw.WriteBytes(pdf);
                Esperar<uint>(dw.StoreAsync());
                Esperar<bool>(dw.FlushAsync());
                dw.DetachStream();
                dw.Dispose();
                entrada.Seek(0);

                PdfDocument doc = Esperar<PdfDocument>(PdfDocument.LoadFromStreamAsync(entrada));
                int total = (int)doc.PageCount;
                if (total < 1) throw new Exception("o PDF não tem páginas");
                if (inicio < 1 || inicio > total) inicio = 1;
                if (fim < inicio || fim > total) fim = total;

                for (int n = inicio; n <= fim; n++)
                {
                    using (PdfPage pg = doc.GetPage((uint)(n - 1)))
                    {
                        // Tamanho da página em DIPs (1/96 pol). Não usa pg.Size: Windows.Foundation.Size é redirecionado
                        // para o System.Runtime.WindowsRuntime.dll e cairia no mesmo erro CS0012 do AsTask.
                        double pw, ph;
                        TamanhoNatural(pg, out pw, out ph);
                        double L = mmLargura > 0 ? mmLargura : pw / 96.0 * 25.4;
                        double A = mmAltura > 0 ? mmAltura : ph / 96.0 * 25.4;
                        int lw = Impressora.Px(L, dpi), lh = Impressora.Px(A, dpi);

                        // Página deitada numa etiqueta em pé (ou o contrário): gira 90°
                        bool girar = Math.Abs(pw - ph) > 1 && ((pw > ph) != (lw > lh));
                        double sw = girar ? ph : pw, sh = girar ? pw : ph;
                        double esc = Math.Min(lw / sw, lh / sh);
                        int rw = Math.Max(1, (int)Math.Round(sw * esc)), rh = Math.Max(1, (int)Math.Round(sh * esc));

                        PdfPageRenderOptions op = new PdfPageRenderOptions();
                        op.DestinationWidth = (uint)(girar ? rh : rw);
                        op.DestinationHeight = (uint)(girar ? rw : rh);

                        byte[] png;
                        using (InMemoryRandomAccessStream saida = new InMemoryRandomAccessStream())
                        {
                            EsperarAcao(pg.RenderToStreamAsync(saida, op));
                            png = LerTudo(saida);
                        }

                        Bitmap etiqueta = new Bitmap(lw, lh, PixelFormat.Format24bppRgb);
                        etiqueta.SetResolution(dpi, dpi);
                        using (MemoryStream ms = new MemoryStream(png))
                        using (Bitmap img = new Bitmap(ms))
                        using (Graphics g = Graphics.FromImage(etiqueta))
                        {
                            if (girar) img.RotateFlip(RotateFlipType.Rotate90FlipNone);
                            g.Clear(Color.White);
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.DrawImage(img, new Rectangle((lw - rw) / 2, (lh - rh) / 2, rw, rh));
                        }
                        lista.Add(etiqueta);
                    }
                }
            }
            return lista;
#endif
        }

#if !TESTE_LINUX
        // Espera uma operação do Windows terminar sem usar .AsTask()/await: essas extensões ficam no
        // System.Runtime.WindowsRuntime.dll, que o compilador do .NET Framework não liga aos .winmd separados (erro CS0012).
        static void Aguardar(Windows.Foundation.IAsyncInfo op)
        {
            DateTime limite = DateTime.Now.AddSeconds(60);
            while (op.Status == Windows.Foundation.AsyncStatus.Started)
            {
                if (DateTime.Now > limite) { op.Cancel(); throw new TimeoutException("o leitor de PDF do Windows demorou demais"); }
                System.Threading.Thread.Sleep(2);
            }
            if (op.Status == Windows.Foundation.AsyncStatus.Error)
            {
                Exception e = op.ErrorCode;
                throw new Exception("o leitor de PDF do Windows falhou: " + (e != null ? e.Message : "erro desconhecido"), e);
            }
            if (op.Status == Windows.Foundation.AsyncStatus.Canceled) throw new OperationCanceledException("o leitor de PDF do Windows cancelou a operação");
        }

        static void TamanhoNatural(PdfPage pg, out double largura, out double altura)
        {
            using (InMemoryRandomAccessStream s = new InMemoryRandomAccessStream())
            {
                EsperarAcao(pg.RenderToStreamAsync(s));   // sem opções = tamanho natural da página, a 96 dpi
                using (MemoryStream ms = new MemoryStream(LerTudo(s)))
                using (Image img = Image.FromStream(ms))
                {
                    largura = img.Width;
                    altura = img.Height;
                }
            }
        }

        static T Esperar<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            Aguardar(op);
            return op.GetResults();
        }

        static void EsperarAcao(Windows.Foundation.IAsyncAction op)
        {
            Aguardar(op);
            op.GetResults();
        }

        static byte[] LerTudo(IRandomAccessStream s)
        {
            uint tam = (uint)s.Size;
            byte[] b = new byte[tam];
            DataReader dr = new DataReader(s.GetInputStreamAt(0));
            Esperar<uint>(dr.LoadAsync(tam));
            dr.ReadBytes(b);
            dr.Dispose();
            return b;
        }
#endif

        // Gira (0/90/180/270) e deixa só preto e branco, para o código de barras sair nítido
        public static Bitmap Acabamento(Bitmap origem, int rotacao, int limiar)
        {
            Bitmap b = origem;
            switch (((rotacao % 360) + 360) % 360)
            {
                case 90: b.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                case 180: b.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                case 270: b.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
            }
            if (limiar <= 0 || limiar >= 255) return b;
            if (b.PixelFormat != PixelFormat.Format24bppRgb)
            {
                Bitmap c = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
                c.SetResolution(b.HorizontalResolution, b.VerticalResolution);
                using (Graphics g = Graphics.FromImage(c)) { g.Clear(Color.White); g.DrawImage(b, 0, 0, b.Width, b.Height); }
                b.Dispose();
                b = c;
            }
            Rectangle r = new Rectangle(0, 0, b.Width, b.Height);
            BitmapData bd = b.LockBits(r, ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
            try
            {
                int bytes = Math.Abs(bd.Stride) * b.Height;
                byte[] px = new byte[bytes];
                Marshal.Copy(bd.Scan0, px, 0, bytes);
                for (int y = 0; y < b.Height; y++)
                {
                    int linha = y * bd.Stride;
                    for (int x = 0; x < b.Width; x++)
                    {
                        int i = linha + x * 3;
                        int lum = (px[i] * 114 + px[i + 1] * 587 + px[i + 2] * 299) / 1000;
                        byte v = lum < limiar ? (byte)0 : (byte)255;
                        px[i] = v; px[i + 1] = v; px[i + 2] = v;
                    }
                }
                Marshal.Copy(px, 0, bd.Scan0, bytes);
            }
            finally { b.UnlockBits(bd); }
            return b;
        }
    }
}

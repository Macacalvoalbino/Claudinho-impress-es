// Conversa com a impressora pelo spooler do Windows (winspool): acha as impressoras USB, lê o estado
// (sem papel, tampa aberta...) e imprime a imagem da etiqueta pelo driver (modo IMAGEM, só com driver da Elgin).
// Sem driver, o envio é feito por Direto.cs e Comandos.cs.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Runtime.InteropServices;

namespace ImpressoraSpx
{
    public class InfoImpressora
    {
        public string Nome;
        public string Porta;
        public string Driver;
        public uint Status;
        public uint Atributos;
        public uint Trabalhos;
    }

    public class TrabalhoSpooler
    {
        public uint Id;
        public string Documento;
        public uint Status;
    }

    public static partial class Impressora
    {
        // ---- winspool ----
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PRINTER_INFO_2
        {
            public string pServerName;
            public string pPrinterName;
            public string pShareName;
            public string pPortName;
            public string pDriverName;
            public string pComment;
            public string pLocation;
            public IntPtr pDevMode;
            public string pSepFile;
            public string pPrintProcessor;
            public string pDatatype;
            public string pParameters;
            public IntPtr pSecurityDescriptor;
            public uint Attributes;
            public uint Priority;
            public uint DefaultPriority;
            public uint StartTime;
            public uint UntilTime;
            public uint Status;
            public uint cJobs;
            public uint AveragePPM;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEMTIME
        {
            public ushort a, b, c, d, e, f, g, h;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct JOB_INFO_1
        {
            public uint JobId;
            public string pPrinterName;
            public string pMachineName;
            public string pUserName;
            public string pDocument;
            public string pDatatype;
            public string pStatus;
            public uint Status;
            public uint Priority;
            public uint Position;
            public uint TotalPages;
            public uint PagesPrinted;
            public SYSTEMTIME Submitted;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool EnumPrinters(uint flags, string name, uint level, IntPtr buf, uint cb, out uint needed, out uint returned);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool OpenPrinter(string name, out IntPtr h, IntPtr def);
        [DllImport("winspool.drv", SetLastError = true)]
        static extern bool ClosePrinter(IntPtr h);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetPrinter(IntPtr h, uint level, IntPtr buf, uint cb, out uint needed);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool EnumJobs(IntPtr h, uint first, uint count, uint level, IntPtr buf, uint cb, out uint needed, out uint returned);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetJob(IntPtr h, uint jobId, uint level, IntPtr job, uint command);

        const uint PRINTER_ENUM_LOCAL = 0x2;
        const uint PRINTER_ENUM_CONNECTIONS = 0x4;
        const uint JOB_CONTROL_DELETE = 5;

        // PRINTER_STATUS_*
        const uint ST_PAUSED = 0x1, ST_ERROR = 0x2, ST_PAPER_JAM = 0x8, ST_PAPER_OUT = 0x10, ST_PAPER_PROBLEM = 0x40,
                   ST_OFFLINE = 0x80, ST_BUSY = 0x200, ST_PRINTING = 0x400, ST_NOT_AVAILABLE = 0x1000,
                   ST_NO_TONER = 0x40000, ST_USER_INTERVENTION = 0x100000, ST_DOOR_OPEN = 0x400000, ST_SERVER_UNKNOWN = 0x800000;
        const uint ATTR_WORK_OFFLINE = 0x400;

        // JOB_STATUS_*
        public const uint JOB_PAUSED = 0x1, JOB_ERROR = 0x2, JOB_OFFLINE = 0x20, JOB_PAPEROUT = 0x40,
                          JOB_BLOCKED = 0x200, JOB_USER_INTERVENTION = 0x400;

        public static List<InfoImpressora> Listar()
        {
            List<InfoImpressora> lista = new List<InfoImpressora>();
            uint flags = PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS;
            uint precisa, qtd;
            EnumPrinters(flags, null, 2, IntPtr.Zero, 0, out precisa, out qtd);
            if (precisa == 0) return lista;
            IntPtr buf = Marshal.AllocHGlobal((int)precisa);
            try
            {
                if (!EnumPrinters(flags, null, 2, buf, precisa, out precisa, out qtd)) return lista;
                int tam = Marshal.SizeOf(typeof(PRINTER_INFO_2));
                for (int i = 0; i < qtd; i++)
                {
                    PRINTER_INFO_2 p = (PRINTER_INFO_2)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + i * tam), typeof(PRINTER_INFO_2));
                    lista.Add(Converter(p));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return lista;
        }

        static InfoImpressora Converter(PRINTER_INFO_2 p)
        {
            InfoImpressora i = new InfoImpressora();
            i.Nome = p.pPrinterName ?? "";
            i.Porta = p.pPortName ?? "";
            i.Driver = p.pDriverName ?? "";
            i.Status = p.Status;
            i.Atributos = p.Attributes;
            i.Trabalhos = p.cJobs;
            return i;
        }

        // Impressoras na porta USB (USB001...). Se nenhuma, aceita uma Elgin em outra porta.
        public static List<InfoImpressora> ListarUsb()
        {
            List<InfoImpressora> todas = Listar();
            List<InfoImpressora> usb = new List<InfoImpressora>();
            foreach (InfoImpressora i in todas)
                if (i.Porta.ToUpperInvariant().Contains("USB")) usb.Add(i);
            if (usb.Count == 0)
                foreach (InfoImpressora i in todas)
                    if ((i.Nome + " " + i.Driver).ToUpperInvariant().Contains("ELGIN")) usb.Add(i);
            return usb;
        }

        public static InfoImpressora Ler(string nome)
        {
            IntPtr h;
            if (string.IsNullOrEmpty(nome) || !OpenPrinter(nome, out h, IntPtr.Zero)) return null;
            try
            {
                uint precisa;
                GetPrinter(h, 2, IntPtr.Zero, 0, out precisa);
                if (precisa == 0) return null;
                IntPtr buf = Marshal.AllocHGlobal((int)precisa);
                try
                {
                    if (!GetPrinter(h, 2, buf, precisa, out precisa)) return null;
                    return Converter((PRINTER_INFO_2)Marshal.PtrToStructure(buf, typeof(PRINTER_INFO_2)));
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally { ClosePrinter(h); }
        }

        public static List<TrabalhoSpooler> Trabalhos(string nome)
        {
            List<TrabalhoSpooler> lista = new List<TrabalhoSpooler>();
            IntPtr h;
            if (string.IsNullOrEmpty(nome) || !OpenPrinter(nome, out h, IntPtr.Zero)) return lista;
            try
            {
                uint precisa, qtd;
                EnumJobs(h, 0, 999, 1, IntPtr.Zero, 0, out precisa, out qtd);
                if (precisa == 0) return lista;
                IntPtr buf = Marshal.AllocHGlobal((int)precisa);
                try
                {
                    if (!EnumJobs(h, 0, 999, 1, buf, precisa, out precisa, out qtd)) return lista;
                    int tam = Marshal.SizeOf(typeof(JOB_INFO_1));
                    for (int i = 0; i < qtd; i++)
                    {
                        JOB_INFO_1 j = (JOB_INFO_1)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + i * tam), typeof(JOB_INFO_1));
                        TrabalhoSpooler t = new TrabalhoSpooler();
                        t.Id = j.JobId;
                        t.Documento = j.pDocument ?? "";
                        t.Status = j.Status;
                        lista.Add(t);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally { ClosePrinter(h); }
            return lista;
        }

        public static void CancelarTrabalhos(string nome, string prefixoDocumento)
        {
            List<TrabalhoSpooler> lista = Trabalhos(nome);
            if (lista.Count == 0) return;
            IntPtr h;
            if (!OpenPrinter(nome, out h, IntPtr.Zero)) return;
            try
            {
                foreach (TrabalhoSpooler t in lista)
                    if (t.Documento.StartsWith(prefixoDocumento, StringComparison.OrdinalIgnoreCase))
                        SetJob(h, t.Id, 0, IntPtr.Zero, JOB_CONTROL_DELETE);
            }
            finally { ClosePrinter(h); }
        }

        // Traduz o estado do Windows para o que a janela mostra
        public static void Classificar(InfoImpressora i, out Cor cor, out string texto, out bool bloqueada, out bool desconectada)
        {
            bloqueada = false;
            desconectada = false;
            if (i == null) { cor = Cor.Vermelho; texto = "Desconectada"; bloqueada = true; desconectada = true; return; }
            uint s = i.Status;
            if ((i.Atributos & ATTR_WORK_OFFLINE) != 0 || (s & (ST_OFFLINE | ST_NOT_AVAILABLE)) != 0)
            { cor = Cor.Vermelho; texto = "Desconectada"; bloqueada = true; desconectada = true; return; }
            if ((s & (ST_PAPER_OUT | ST_PAPER_PROBLEM | ST_NO_TONER)) != 0) { cor = Cor.Vermelho; texto = "Sem papel"; bloqueada = true; return; }
            if ((s & ST_DOOR_OPEN) != 0) { cor = Cor.Vermelho; texto = "Tampa aberta"; bloqueada = true; return; }
            if ((s & ST_PAUSED) != 0) { cor = Cor.Vermelho; texto = "Pausada"; bloqueada = true; return; }
            if ((s & (ST_ERROR | ST_PAPER_JAM | ST_USER_INTERVENTION)) != 0) { cor = Cor.Vermelho; texto = "Erro"; bloqueada = true; return; }
            if ((s & ST_SERVER_UNKNOWN) != 0) { cor = Cor.Cinza; texto = "Sem informação"; return; }
            if ((s & (ST_PRINTING | ST_BUSY)) != 0) { cor = Cor.Azul; texto = "Imprimindo"; return; }
            cor = Cor.Verde;
            texto = "Pronta";
        }

        // Estado de um trabalho preso no spooler (a impressora parou no meio)
        public static string ProblemaDoTrabalho(uint status)
        {
            if ((status & JOB_PAPEROUT) != 0) return "Sem papel";
            if ((status & JOB_OFFLINE) != 0) return "Desconectada";
            if ((status & JOB_PAUSED) != 0) return "Pausada";
            if ((status & (JOB_ERROR | JOB_BLOCKED | JOB_USER_INTERVENTION)) != 0) return "Erro";
            return null;
        }

        public static int DpiDoDriver(string nome)
        {
            try
            {
                PrinterSettings ps = new PrinterSettings();
                ps.PrinterName = nome;
                if (!ps.IsValid) return 203;
                int x = ps.DefaultPageSettings.PrinterResolution.X;
                if (x >= 100 && x <= 1200) return x;
            }
            catch { }
            return 203;
        }

        // Manda as páginas (já no tamanho certo, em pixels do DPI da impressora) para o driver
        public static void Imprimir(string nome, List<Bitmap> paginas, double mmLargura, double mmAltura, string documento)
        {
            PrintDocument pd = new PrintDocument();
            try
            {
                pd.PrinterSettings.PrinterName = nome;
                if (!pd.PrinterSettings.IsValid) throw new Exception("a impressora \"" + nome + "\" não existe mais no Windows");
                pd.DocumentName = documento;
                pd.PrintController = new StandardPrintController();   // sem a janelinha "Imprimindo..."
                int w = (int)Math.Round(mmLargura / 25.4 * 100.0);   // centésimos de polegada
                int h = (int)Math.Round(mmAltura / 25.4 * 100.0);
                PaperSize papel = new PaperSize("SPX " + Math.Round(mmLargura) + "x" + Math.Round(mmAltura), w, h);
                pd.DefaultPageSettings.PaperSize = papel;
                pd.DefaultPageSettings.Landscape = false;
                pd.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
                pd.OriginAtMargins = false;
                float dx = (float)(Config.Atual.DeslocarXmm / 25.4 * 100.0);
                float dy = (float)(Config.Atual.DeslocarYmm / 25.4 * 100.0);
                int indice = 0;
                pd.PrintPage += delegate(object s, PrintPageEventArgs e)
                {
                    Graphics g = e.Graphics;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.SmoothingMode = SmoothingMode.None;
                    float hx = e.PageSettings.HardMarginX, hy = e.PageSettings.HardMarginY;
                    g.DrawImage(paginas[indice], new RectangleF(-hx + dx, -hy + dy, w, h));
                    indice++;
                    e.HasMorePages = indice < paginas.Count;
                };
                pd.Print();
            }
            catch (Win32Exception ex) { throw new Exception("o Windows recusou a impressão: " + ex.Message); }
            finally { pd.Dispose(); }
        }

        public static int Px(double mm, int dpi) { return Math.Max(8, (int)Math.Round(mm / 25.4 * dpi)); }

        // Etiqueta de teste 70 x 40 (cabe nas duas bobinas)
        public static Bitmap EtiquetaTeste(int dpi)
        {
            int w = Px(70, dpi), h = Px(40, dpi);
            Bitmap b = new Bitmap(w, h);
            b.SetResolution(dpi, dpi);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.White);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
                float m = dpi / 25.4f * 2;   // 2 mm
                using (Pen p = new Pen(Color.Black, Math.Max(2, dpi / 100)))
                    g.DrawRectangle(p, m, m, w - 2 * m, h - 2 * m);
                using (Font f1 = new Font("Arial", 14, FontStyle.Bold, GraphicsUnit.Point))
                using (Font f2 = new Font("Arial", 9, FontStyle.Regular, GraphicsUnit.Point))
                {
                    g.DrawString("IMPRESSORA SPX", f1, Brushes.Black, m * 2, m * 2);
                    g.DrawString("Etiqueta de teste 70 x 40 mm · " + Comandos.Normalizar(Config.Atual.Linguagem), f2, Brushes.Black, m * 2, h * 0.38f);
                    g.DrawString(DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"), f2, Brushes.Black, m * 2, h * 0.52f);
                }
                // listras para conferir nitidez (parecido com código de barras)
                float x = m * 2, y = h * 0.70f, alt = h * 0.18f;
                int[] larg = { 2, 1, 3, 1, 1, 2, 4, 1, 2, 2, 1, 3, 1, 1, 2, 3, 1, 2, 1, 4, 2, 1, 1, 3 };
                float un = Math.Max(1, dpi / 100f);
                for (int i = 0; i < larg.Length && x < w - m * 2; i++)
                {
                    float lw = larg[i] * un;
                    if (i % 2 == 0) g.FillRectangle(Brushes.Black, x, y, lw, alt);
                    x += lw;
                }
            }
            return b;
        }
    }
}

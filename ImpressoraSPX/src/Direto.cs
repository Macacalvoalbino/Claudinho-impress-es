// Envio sem driver.
// 1) UsbDireto: fala com a impressora pela porta USB, pelo "Suporte para impressão USB" que já vem no Windows
//    (usbprint.sys). Não precisa de impressora instalada, nem de driver da Elgin, nem de administrador.
// 2) Impressora.ImprimirBruto (aqui embaixo): manda os mesmos bytes por uma impressora do Windows em modo RAW.
//    Serve com qualquer driver, até o "Genérico / Somente texto", porque o driver não mexe nos bytes.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ImpressoraSpx
{
    public class DispositivoUsb
    {
        public string Nome;        // o que a janela mostra: "USB direto: ELGIN L42PRO"
        public string Caminho;     // \\?\usb#vid_...#{28d78fad-...}
        public string Id1284;      // MFG:...;MDL:...;CMD:... (o que a impressora diz de si)
    }

    public static class UsbDireto
    {
        public const string Prefixo = "USB direto: ";
        static Guid GUID_USBPRINT = new Guid("28d78fad-5a12-11d1-ae5b-0000f803a8c2");

        const uint DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10;
        const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
        const uint IOCTL_USBPRINT_GET_LPT_STATUS = 0x220030, IOCTL_USBPRINT_GET_1284_ID = 0x220034;
        const int ERROR_IO_PENDING = 997, ERROR_NO_MORE_ITEMS = 259;

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid guid, int index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int needed, IntPtr devInfo);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, int inSize, byte[] outBuf, int outSize, out int ret, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteFile(SafeFileHandle h, IntPtr buf, int len, IntPtr written, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr ov, out int transferred, bool wait);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CancelIo(SafeFileHandle h);

        static readonly object trava = new object();
        static List<DispositivoUsb> ultimos = new List<DispositivoUsb>();
        // Enquanto uma etiqueta sai, ninguém mais abre a porta (o estado é lido antes e depois)
        public static readonly object Porta = new object();

        // Impressoras ligadas agora no USB que o Windows reconhece como impressora (com ou sem driver instalado)
        public static List<DispositivoUsb> Listar()
        {
            List<DispositivoUsb> lista = new List<DispositivoUsb>();
            IntPtr set = SetupDiGetClassDevs(ref GUID_USBPRINT, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return lista;
            try
            {
                for (int i = 0; i < 32; i++)
                {
                    SP_DEVICE_INTERFACE_DATA d = new SP_DEVICE_INTERFACE_DATA();
                    d.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref GUID_USBPRINT, i, ref d)) break;
                    int precisa;
                    SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out precisa, IntPtr.Zero);
                    if (precisa <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(precisa);
                    try
                    {
                        // cbSize da estrutura SP_DEVICE_INTERFACE_DETAIL_DATA_W: 8 no Windows 64 bits, 6 no 32 bits
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, precisa, out precisa, IntPtr.Zero)) continue;
                        string caminho = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                        if (string.IsNullOrEmpty(caminho)) continue;
                        DispositivoUsb u = new DispositivoUsb();
                        u.Caminho = caminho;
                        u.Id1284 = LerId(caminho);
                        lista.Add(u);
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }

            // nomes que a pessoa entende; dois iguais ganham (2), (3)...
            Dictionary<string, int> vistos = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (DispositivoUsb u in lista)
            {
                string nome = Modelo(u.Id1284, u.Caminho);
                int n;
                vistos.TryGetValue(nome, out n);
                vistos[nome] = ++n;
                u.Nome = Prefixo + nome + (n > 1 ? " (" + n + ")" : "");
            }
            lock (trava) ultimos = lista;
            return lista;
        }

        public static DispositivoUsb Achar(string nome)
        {
            lock (trava)
                foreach (DispositivoUsb u in ultimos)
                    if (string.Equals(u.Nome, nome, StringComparison.OrdinalIgnoreCase)) return u;
            return null;
        }

        public static bool EhDireto(string nome)
        {
            return nome != null && nome.StartsWith(Prefixo, StringComparison.Ordinal);
        }

        // "MFG:ELGIN;MDL:L42PRO;" -> "ELGIN L42PRO". Sem isso, usa o VID/PID do caminho.
        static string Modelo(string id, string caminho)
        {
            string mfg = Campo1284(id, "MFG", "MANUFACTURER"), mdl = Campo1284(id, "MDL", "MODEL");
            string nome = (mfg + " " + mdl).Trim();
            if (mdl.Length > 0 && mfg.Length > 0 && mdl.StartsWith(mfg, StringComparison.OrdinalIgnoreCase)) nome = mdl;
            if (nome.Length > 0) return nome;
            string c = (caminho ?? "").ToUpperInvariant();
            int v = c.IndexOf("VID_"), p = c.IndexOf("PID_");
            if (v >= 0 && p >= 0 && v + 8 <= c.Length && p + 8 <= c.Length)
                return "impressora USB " + c.Substring(v + 4, 4) + ":" + c.Substring(p + 4, 4);
            return "impressora USB";
        }

        public static string Campo1284(string id, params string[] chaves)
        {
            if (string.IsNullOrEmpty(id)) return "";
            foreach (string parte in id.Split(';'))
            {
                int k = parte.IndexOf(':');
                if (k <= 0) continue;
                string chave = parte.Substring(0, k).Trim();
                foreach (string c in chaves)
                    if (string.Equals(chave, c, StringComparison.OrdinalIgnoreCase)) return parte.Substring(k + 1).Trim();
            }
            return "";
        }

        static SafeFileHandle Abrir(string caminho, bool overlapped)
        {
            return CreateFile(caminho, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING,
                              overlapped ? FILE_FLAG_OVERLAPPED : 0, IntPtr.Zero);
        }

        static string LerId(string caminho)
        {
            try
            {
                using (SafeFileHandle h = Abrir(caminho, false))
                {
                    if (h.IsInvalid) return "";
                    byte[] buf = new byte[1024];
                    int ret;
                    if (!DeviceIoControl(h, IOCTL_USBPRINT_GET_1284_ID, IntPtr.Zero, 0, buf, buf.Length, out ret, IntPtr.Zero) || ret <= 2) return "";
                    // os 2 primeiros bytes são o tamanho
                    return Encoding.ASCII.GetString(buf, 2, ret - 2).Trim('\0', ' ');
                }
            }
            catch { return ""; }
        }

        // Byte de estado da porta (padrão IEEE 1284): 0x20 = sem papel, 0x10 = selecionada (online), 0x08 = sem erro.
        // -1 = não deu para ler (a impressora ou o cabo não informa). -3 = uma etiqueta está saindo agora.
        public static int LerEstado(string caminho)
        {
            if (!System.Threading.Monitor.TryEnter(Porta)) return -3;
            try
            {
                try
                {
                    using (SafeFileHandle h = Abrir(caminho, false))
                    {
                        if (h.IsInvalid) return -2;   // não abriu: desligada, cabo solto ou presa por outro programa
                        byte[] buf = new byte[1];
                        int ret;
                        if (!DeviceIoControl(h, IOCTL_USBPRINT_GET_LPT_STATUS, IntPtr.Zero, 0, buf, 1, out ret, IntPtr.Zero) || ret < 1) return -1;
                        return buf[0];
                    }
                }
                catch { return -1; }
            }
            finally { System.Threading.Monitor.Exit(Porta); }
        }

        // Manda os bytes para a impressora. Se ela não aceitar nada por "limite" segundos (sem papel, tampa aberta),
        // desiste e avisa: a etiqueta continua na fila.
        public static void Enviar(string caminho, byte[] dados, int limiteSegundos)
        {
            lock (Porta)
            {
                using (SafeFileHandle h = Abrir(caminho, true))
                {
                    if (h.IsInvalid)
                        throw new Exception("não consegui abrir a porta USB da impressora (" + new Win32Exception(Marshal.GetLastWin32Error()).Message + ")");
                    int tamOv = Marshal.SizeOf(typeof(NativeOverlapped));
                    IntPtr ov = Marshal.AllocHGlobal(tamOv);
                    GCHandle fixo = GCHandle.Alloc(dados, GCHandleType.Pinned);
                    try
                    {
                        using (ManualResetEvent evento = new ManualResetEvent(false))
                        {
                            int enviado = 0;
                            while (enviado < dados.Length)
                            {
                                int pedaco = Math.Min(16384, dados.Length - enviado);
                                NativeOverlapped n = new NativeOverlapped();
                                n.EventHandle = evento.SafeWaitHandle.DangerousGetHandle();
                                Marshal.StructureToPtr(n, ov, false);
                                evento.Reset();
                                IntPtr origem = new IntPtr(fixo.AddrOfPinnedObject().ToInt64() + enviado);
                                if (!WriteFile(h, origem, pedaco, IntPtr.Zero, ov))
                                {
                                    int erro = Marshal.GetLastWin32Error();
                                    if (erro != ERROR_IO_PENDING)
                                        throw new Exception("a porta USB recusou os dados (" + new Win32Exception(erro).Message + ")");
                                    if (!evento.WaitOne(limiteSegundos * 1000))
                                    {
                                        CancelIo(h);
                                        int lixo;
                                        GetOverlappedResult(h, ov, out lixo, true);   // espera o cancelamento antes de soltar a memória
                                        throw new Exception("a impressora parou de receber (sem papel, tampa aberta ou travada?)");
                                    }
                                }
                                int feito;
                                if (!GetOverlappedResult(h, ov, out feito, true))
                                    throw new Exception("a porta USB falhou no meio do envio (" + new Win32Exception(Marshal.GetLastWin32Error()).Message + ")");
                                if (feito <= 0) throw new Exception("a impressora não aceitou os dados");
                                enviado += feito;
                            }
                        }
                    }
                    finally
                    {
                        fixo.Free();
                        Marshal.FreeHGlobal(ov);
                    }
                }
            }
        }
    }

    public static partial class Impressora
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DOC_INFO_1
        {
            public string pDocName;
            public string pOutputFile;
            public string pDatatype;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int StartDocPrinter(IntPtr h, int level, ref DOC_INFO_1 di);
        [DllImport("winspool.drv", SetLastError = true)]
        static extern bool EndDocPrinter(IntPtr h);
        [DllImport("winspool.drv", SetLastError = true)]
        static extern bool StartPagePrinter(IntPtr h);
        [DllImport("winspool.drv", SetLastError = true)]
        static extern bool EndPagePrinter(IntPtr h);
        [DllImport("winspool.drv", SetLastError = true)]
        static extern bool WritePrinter(IntPtr h, byte[] buf, int len, out int written);

        // Bytes prontos (PPLB/PPLZ) para uma impressora do Windows, sem o driver desenhar nada
        public static void ImprimirBruto(string nome, byte[] dados, string documento)
        {
            IntPtr h;
            if (!OpenPrinter(nome, out h, IntPtr.Zero)) throw new Exception("a impressora \"" + nome + "\" não existe mais no Windows");
            try
            {
                DOC_INFO_1 di = new DOC_INFO_1();
                di.pDocName = documento;
                di.pDatatype = "RAW";
                if (StartDocPrinter(h, 1, ref di) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                try
                {
                    StartPagePrinter(h);
                    int escrito;
                    if (!WritePrinter(h, dados, dados.Length, out escrito) || escrito != dados.Length)
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    EndPagePrinter(h);
                }
                finally { EndDocPrinter(h); }
            }
            catch (Win32Exception ex) { throw new Exception("o Windows recusou a impressão: " + ex.Message); }
            finally { ClosePrinter(h); }
        }
    }
}

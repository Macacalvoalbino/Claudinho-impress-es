// A janela "Impressora SPX" e o círculo colorido perto do relógio.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace ImpressoraSpx
{
    public class Janela : Form
    {
        static readonly Color Verde = Color.FromArgb(30, 142, 62);
        static readonly Color Azul = Color.FromArgb(26, 115, 232);
        static readonly Color Vermelho = Color.FromArgb(217, 48, 37);
        static readonly Color Cinza = Color.FromArgb(128, 134, 139);
        static readonly Color Fundo = SystemColors.Control;
        static readonly Color Amarelo = Color.FromArgb(255, 236, 153);

        Label lblEstado, lblModelo, lblSpx, lblHoje, lblFila, lblAviso, lblEscolha;
        ComboBox cmbImpressora, cmbLinguagem;
        Panel pnlAviso;
        Button btnHttps, btnTeste, btnReimprimir, btnPasta, btnDescartar, btnSair;
        CheckBox chkInicio;
        ListView lvFila;
        PictureBox picUltima;
        NotifyIcon icone;
        System.Windows.Forms.Timer relogio;
        EventWaitHandle mostrar;
        Dictionary<Cor, Icon> icones = new Dictionary<Cor, Icon>();

        int versaoVista = -1;
        bool saindo;
        bool estavaTravada;
        DateTime ultimoBalao = DateTime.MinValue;
        DateTime miniaturaVista = DateTime.MinValue;
        Cor corIcone = (Cor)(-1);
        bool atualizandoCombo;

        public Janela()
        {
            Text = "Impressora SPX";
            Font = new Font("Segoe UI", 9.75f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 600);
            AutoScaleMode = AutoScaleMode.Font;

            lblEstado = new Label();
            lblEstado.Font = new Font("Segoe UI", 22f, FontStyle.Bold);
            lblEstado.SetBounds(16, 10, 528, 46);
            lblEstado.Text = "Procurando a impressora...";
            lblEstado.ForeColor = Cinza;

            lblModelo = new Label();
            lblModelo.SetBounds(18, 56, 526, 22);

            lblEscolha = new Label();
            lblEscolha.Text = "Impressora:";
            lblEscolha.SetBounds(18, 84, 80, 24);
            cmbImpressora = new ComboBox();
            cmbImpressora.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbImpressora.SetBounds(100, 81, 340, 26);
            cmbImpressora.SelectedIndexChanged += delegate
            {
                if (atualizandoCombo || cmbImpressora.SelectedItem == null) return;
                Config.TrocarImpressora(Convert.ToString(cmbImpressora.SelectedItem));
                Log.Info("Impressora escolhida: " + cmbImpressora.SelectedItem);
                Monitor.Acordar.Set();
            };

            lblSpx = new Label();
            lblSpx.SetBounds(18, 114, 526, 22);
            lblHoje = new Label();
            lblHoje.SetBounds(18, 136, 526, 22);

            pnlAviso = new Panel();
            pnlAviso.BackColor = Amarelo;
            pnlAviso.SetBounds(16, 162, 528, 70);
            pnlAviso.Visible = false;
            lblAviso = new Label();
            lblAviso.SetBounds(8, 6, 390, 58);
            btnHttps = new Button();
            btnHttps.Text = "Ativar HTTPS";
            btnHttps.SetBounds(404, 18, 116, 34);
            btnHttps.BackColor = SystemColors.ButtonFace;
            btnHttps.Click += delegate { AtivarHttps(); };
            pnlAviso.Controls.Add(lblAviso);
            pnlAviso.Controls.Add(btnHttps);

            lblFila = new Label();
            lblFila.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            lblFila.SetBounds(16, 238, 528, 30);

            lvFila = new ListView();
            lvFila.View = View.Details;
            lvFila.FullRowSelect = true;
            lvFila.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lvFila.Columns.Add("Chegou", 90);
            lvFila.Columns.Add("Etiqueta", 110);
            lvFila.Columns.Add("Tamanho", 90);
            lvFila.SetBounds(16, 272, 312, 180);

            picUltima = new PictureBox();
            picUltima.SizeMode = PictureBoxSizeMode.Zoom;
            picUltima.BorderStyle = BorderStyle.FixedSingle;
            picUltima.BackColor = Color.White;
            picUltima.SetBounds(340, 272, 204, 180);

            btnTeste = Botao("Imprimir teste", 16, 466, 170);
            btnTeste.Click += delegate { Fila.AdicionarTeste(); };
            btnReimprimir = Botao("Reimprimir última", 195, 466, 170);
            btnReimprimir.Click += delegate
            {
                if (!Fila.ReimprimirUltima())
                    MessageBox.Show(this, "Ainda não saiu nenhuma etiqueta do SPX para reimprimir.", "Impressora SPX", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            btnPasta = Botao("Abrir pasta de registros", 374, 466, 170);
            btnPasta.Click += delegate { try { Process.Start("explorer.exe", "\"" + Pastas.Dados + "\""); } catch { } };
            btnDescartar = Botao("Descartar fila", 16, 508, 170);
            btnDescartar.Click += delegate { Descartar(); };
            // Linguagem dos comandos. A L42 Pro reconhece sozinha; se o teste não sair, troque aqui.
            cmbLinguagem = new ComboBox();
            cmbLinguagem.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbLinguagem.SetBounds(195, 512, 170, 26);
            cmbLinguagem.Items.AddRange(new object[] { "Linguagem: PPLB (EPL)", "Linguagem: PPLZ (ZPL)", "Imagem pelo driver" });
            string ling = Comandos.Normalizar(Config.Atual.Linguagem);
            cmbLinguagem.SelectedIndex = ling == Comandos.PPLZ ? 1 : ling == Comandos.IMAGEM ? 2 : 0;
            cmbLinguagem.SelectedIndexChanged += delegate
            {
                string nova = cmbLinguagem.SelectedIndex == 1 ? Comandos.PPLZ : cmbLinguagem.SelectedIndex == 2 ? Comandos.IMAGEM : Comandos.PPLB;
                if (nova == Comandos.Normalizar(Config.Atual.Linguagem)) return;
                Config.TrocarLinguagem(nova);
                Log.Info("Linguagem escolhida: " + nova);
                Monitor.Acordar.Set();
            };
            btnSair = Botao("Sair", 374, 508, 170);
            btnSair.Click += delegate { Sair(); };

            chkInicio = new CheckBox();
            chkInicio.Text = "Abrir junto com o Windows";
            chkInicio.SetBounds(18, 556, 300, 24);
            chkInicio.Checked = Inicio.Ligado;
            chkInicio.CheckedChanged += delegate
            {
                try { Inicio.Ligar(chkInicio.Checked); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Não consegui mudar: " + ex.Message, "Impressora SPX", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            Controls.AddRange(new Control[] { lblEstado, lblModelo, lblEscolha, cmbImpressora, lblSpx, lblHoje, pnlAviso, lblFila, lvFila, picUltima,
                                              btnTeste, btnReimprimir, btnPasta, btnDescartar, cmbLinguagem, btnSair, chkInicio });

            icone = new NotifyIcon();
            icone.Text = "Impressora SPX";
            icone.Icon = Circulo(Cor.Cinza);
            icone.Visible = true;
            icone.DoubleClick += delegate { Mostrar(); };
            ContextMenu menu = new ContextMenu();
            menu.MenuItems.Add("Mostrar janela", delegate { Mostrar(); });
            menu.MenuItems.Add("Imprimir teste", delegate { Fila.AdicionarTeste(); });
            menu.MenuItems.Add("-");
            menu.MenuItems.Add("Sair", delegate { Sair(); });
            icone.ContextMenu = menu;

            // Outra cópia aberta pede para mostrar esta janela
            mostrar = new EventWaitHandle(false, EventResetMode.AutoReset, Programa.NomeMostrar);
            Thread espera = new Thread(delegate()
            {
                while (true)
                {
                    mostrar.WaitOne();
                    try { if (IsHandleCreated) BeginInvoke(new MethodInvoker(Mostrar)); }
                    catch (ObjectDisposedException) { return; }
                    catch { }
                }
            });
            espera.IsBackground = true;
            espera.Start();

            // Aberto por "powershell -WindowStyle Hidden": garante que a primeira exibição não fique escondida
            Shown += delegate { ShowWindow(Handle, 1); Mostrar(); };

            relogio = new System.Windows.Forms.Timer();
            relogio.Interval = 500;
            relogio.Tick += delegate { Atualizar(); };
            relogio.Start();
            Atualizar();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        Button Botao(string texto, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = texto;
            b.SetBounds(x, y, w, 36);
            b.BackColor = SystemColors.ButtonFace;
            b.UseVisualStyleBackColor = true;
            return b;
        }

        static Color DaCor(Cor c)
        {
            switch (c)
            {
                case Cor.Verde: return Verde;
                case Cor.Azul: return Azul;
                case Cor.Vermelho: return Vermelho;
                default: return Cinza;
            }
        }

        Icon Circulo(Cor c)
        {
            Icon i;
            if (icones.TryGetValue(c, out i)) return i;
            using (Bitmap b = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush br = new SolidBrush(DaCor(c))) g.FillEllipse(br, 3, 3, 26, 26);
                    using (Pen p = new Pen(Color.White, 2)) g.DrawEllipse(p, 3, 3, 26, 26);
                }
                i = Icon.FromHandle(b.GetHicon());
            }
            icones[c] = i;
            return i;
        }

        void Atualizar()
        {
            Cor cor; string texto, modelo; bool bloq, desc; List<string> usb; List<ItemFila> fila; DateTime spx; int hoje, versao;
            List<string> avisos = new List<string>(); bool avisoHttps;
            lock (Estado.Trava)
            {
                versao = Estado.Versao;
                cor = Estado.Cor; texto = Estado.Texto; modelo = Estado.Modelo; bloq = Estado.Bloqueada; desc = Estado.Desconectada;
                usb = new List<string>(Estado.ImpressorasUsb); fila = new List<ItemFila>(Estado.Fila);
                spx = Estado.SpxUltimo; hoje = Estado.Hoje;
                avisos.AddRange(Estado.Avisos.Values);
                avisoHttps = Estado.Avisos.ContainsKey("https");
            }

            bool travada = bloq && fila.Count > 0;

            // círculo perto do relógio: "Desconectada" sem etiqueta esperando fica cinza
            Cor ci = (desc && fila.Count == 0) ? Cor.Cinza : cor;
            if (ci != corIcone) { icone.Icon = Circulo(ci); corIcone = ci; }
            string dica = "Impressora SPX: " + texto + (fila.Count > 0 ? " (" + fila.Count + " esperando)" : "");
            icone.Text = dica.Length > 63 ? dica.Substring(0, 63) : dica;

            // aviso perto do relógio na hora e a cada 30 segundos enquanto a fila não anda
            if (travada && (!estavaTravada || (DateTime.Now - ultimoBalao).TotalSeconds >= 30))
            {
                ultimoBalao = DateTime.Now;
                icone.ShowBalloonTip(8000, "Impressora SPX", TextoFila(fila.Count, texto), ToolTipIcon.Warning);
                if (!estavaTravada) Mostrar();
            }
            estavaTravada = travada;

            if (versao == versaoVista && !MiniaturaMudou()) return;
            versaoVista = versao;

            lblEstado.Text = texto;
            lblEstado.ForeColor = travada ? Color.White : DaCor(cor);
            lblModelo.Text = modelo;
            BackColor = travada ? Vermelho : Fundo;
            foreach (Control c in new Control[] { lblModelo, lblSpx, lblHoje, lblFila, lblEscolha, chkInicio })
                c.ForeColor = travada ? Color.White : SystemColors.ControlText;

            bool varias = usb.Count > 1;
            lblEscolha.Visible = varias; cmbImpressora.Visible = varias;
            if (varias)
            {
                atualizandoCombo = true;
                string atual = Config.Atual.Impressora;
                bool igual = cmbImpressora.Items.Count == usb.Count;
                for (int k = 0; igual && k < usb.Count; k++) igual = Convert.ToString(cmbImpressora.Items[k]) == usb[k];
                if (!igual) { cmbImpressora.Items.Clear(); foreach (string n in usb) cmbImpressora.Items.Add(n); }
                string usada;
                lock (Estado.Trava) usada = Estado.Impressora;
                int idx = usb.IndexOf(usada);
                if (idx >= 0 && cmbImpressora.SelectedIndex != idx) cmbImpressora.SelectedIndex = idx;
                atualizandoCombo = false;
            }

            lblSpx.Text = spx == DateTime.MinValue ? "O SPX ainda não falou com o programa." :
                ("SPX conectado às " + spx.ToString("HH:mm:ss") + (spx.Date != DateTime.Today ? " de " + spx.ToString("dd/MM") : ""));
            lblHoje.Text = "Etiquetas que saíram hoje: " + hoje;

            pnlAviso.Visible = avisos.Count > 0;
            lblAviso.Text = string.Join("\r\n", avisos.ToArray());
            btnHttps.Visible = avisoHttps;
            lblAviso.Width = avisoHttps ? 390 : 512;

            if (fila.Count == 0) lblFila.Text = "Nenhuma etiqueta esperando.";
            else if (travada) lblFila.Text = TextoFila(fila.Count, texto.ToLowerInvariant());
            else lblFila.Text = fila.Count == 1 ? "1 etiqueta na fila" : fila.Count + " etiquetas na fila";
            btnDescartar.Enabled = fila.Count > 0;

            lvFila.BeginUpdate();
            lvFila.Items.Clear();
            foreach (ItemFila i in fila)
            {
                ListViewItem it = new ListViewItem(i.Chegada.ToString("HH:mm:ss"));
                it.SubItems.Add(i.Medida);
                it.SubItems.Add(i.Teste ? "-" : (i.Tamanho / 1024.0).ToString("0.0") + " KB");
                lvFila.Items.Add(it);
            }
            lvFila.EndUpdate();

            CarregarMiniatura();
        }

        static string TextoFila(int n, string motivo)
        {
            return (n == 1 ? "1 etiqueta esperando: " : n + " etiquetas esperando: ") + motivo.ToLowerInvariant();
        }

        bool MiniaturaMudou()
        {
            try
            {
                string p = Path.Combine(Pastas.Etiquetas, "ultima.png");
                return File.Exists(p) && File.GetLastWriteTime(p) != miniaturaVista;
            }
            catch { return false; }
        }

        void CarregarMiniatura()
        {
            try
            {
                string p = Path.Combine(Pastas.Etiquetas, "ultima.png");
                if (!File.Exists(p)) return;
                DateTime m = File.GetLastWriteTime(p);
                if (m == miniaturaVista) return;
                miniaturaVista = m;
                Image velha = picUltima.Image;
                using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(p)))
                using (Image img = Image.FromStream(ms))
                    picUltima.Image = new Bitmap(img);
                if (velha != null) velha.Dispose();
            }
            catch { }
        }

        void Mostrar()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            TopMost = true;
            Activate();
            TopMost = false;
        }

        void Descartar()
        {
            int n;
            lock (Estado.Trava) n = Estado.Fila.Count;
            if (n == 0) return;
            DialogResult r = MessageBox.Show(this,
                (n == 1 ? "Descartar 1 etiqueta que está esperando?" : "Descartar as " + n + " etiquetas que estão esperando?") +
                "\r\n\r\nDepois de descartar, elas não voltam. Use isto se for imprimir de novo pelo SPX.",
                "Impressora SPX", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r == DialogResult.Yes) Fila.Descartar();
        }

        void AtivarHttps()
        {
            try
            {
                if (!Https.Existe) Https.Criar();
                if (!Https.Confiar())
                {
                    MessageBox.Show(this, "O certificado não foi confiado. Clique em Ativar HTTPS de novo e escolha Sim na janela do Windows.",
                        "Impressora SPX", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Estado.TirarAviso("https");
                MessageBox.Show(this, "HTTPS ativado.\r\n\r\nFeche e abra a Impressora SPX de novo: clique em Sair e abra pelo Impressora SPX.cmd.\r\nDepois feche e abra o Chrome.",
                    "Impressora SPX", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Log.Info("Ativar HTTPS falhou: " + ex);
                MessageBox.Show(this, "Não consegui ativar o HTTPS: " + ex.Message, "Impressora SPX", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void Sair()
        {
            int n;
            lock (Estado.Trava) n = Estado.Fila.Count;
            if (n > 0)
            {
                DialogResult r = MessageBox.Show(this, (n == 1 ? "1 etiqueta está esperando." : n + " etiquetas estão esperando.") +
                    " Elas ficam guardadas e saem quando você abrir o programa de novo.\r\n\r\nSair mesmo assim?",
                    "Impressora SPX", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }
            saindo = true;
            relogio.Stop();
            icone.Visible = false;
            icone.Dispose();
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // O X só esconde: o programa continua perto do relógio
            if (!saindo && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                icone.ShowBalloonTip(4000, "Impressora SPX", "Continuo funcionando aqui. Dois cliques no círculo abrem a janela; para fechar de vez use Sair.", ToolTipIcon.Info);
                return;
            }
            if (!saindo) { icone.Visible = false; }
            base.OnFormClosing(e);
        }
    }
}

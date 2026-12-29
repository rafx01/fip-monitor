// FIP Monitor - janela principal (tema escuro), editor de galerias e ícone da bandeja.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FipMonitor
{
    // ------------------------------------------------------ editor de uma galeria
    sealed class SlotEditor : UserControl
    {
        static readonly int[] SlideOptions = { 0, 5, 10, 15, 30, 60, 120, 300, 600 };
        static readonly string[] SlideLabels = { "Desligado", "5 segundos", "10 segundos", "15 segundos", "30 segundos",
                                                 "1 minuto", "2 minutos", "5 minutos", "10 minutos" };

        readonly SlotConfig slot;
        readonly Action changed;
        readonly Action<int> showItem;
        readonly Func<int, int> S;
        readonly TextBox name = new TextBox();
        readonly ListBox list = new ListBox();
        readonly ComboBox fit = new ComboBox();
        readonly ComboBox slide = new ComboBox();
        bool loading;

        public SlotEditor(SlotConfig slot, Func<int, int> S, Action changed, Action<int> showItem)
        {
            this.slot = slot;
            this.changed = changed;
            this.showItem = showItem;
            this.S = S;
            BackColor = Theme.Surface;
            ForeColor = Theme.Fg;

            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, Padding = new Padding(S(12)) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 4; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // nome
            t.Controls.Add(Lbl("Nome"), 0, 0);
            Theme.StyleText(name);
            name.Dock = DockStyle.Fill;
            name.Margin = new Padding(S(8), S(2), 0, S(10));
            t.Controls.Add(name, 1, 0);

            // lista de arquivos (desenhada à mão para combinar com o tema)
            list.Dock = DockStyle.Fill;
            list.IntegralHeight = false;
            list.SelectionMode = SelectionMode.MultiExtended;
            list.AllowDrop = true;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.BackColor = Theme.Field;
            list.ForeColor = Theme.Fg;
            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = S(26);
            list.Margin = new Padding(0, 0, 0, S(8));
            list.DrawItem += DrawListItem;
            Theme.DarkNative(list, "DarkMode_Explorer");
            t.Controls.Add(list, 0, 1);
            t.SetColumnSpan(list, 2);

            // ações
            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0) };
            actions.Controls.Add(Btn("Adicionar…", true, (s, e) => AddDialog()));
            actions.Controls.Add(Btn("Remover", false, (s, e) => RemoveSelected()));
            actions.Controls.Add(Btn("Subir", false, (s, e) => MoveSelected(-1)));
            actions.Controls.Add(Btn("Descer", false, (s, e) => MoveSelected(+1)));
            actions.Controls.Add(Btn("Mostrar no painel", false, (s, e) => ShowSelected()));
            t.Controls.Add(actions, 0, 2);
            t.SetColumnSpan(actions, 2);

            // encaixe
            t.Controls.Add(Lbl("Encaixe"), 0, 3);
            Theme.StyleCombo(fit);
            fit.Items.AddRange(new object[] { "Preencher a tela (corta as sobras)", "Mostrar inteira (com bordas pretas)" });
            fit.Width = S(270);
            fit.Margin = new Padding(S(8), S(10), 0, S(4));
            t.Controls.Add(fit, 1, 3);

            // troca automática
            t.Controls.Add(Lbl("Trocar sozinho"), 0, 4);
            Theme.StyleCombo(slide);
            slide.Items.AddRange(SlideLabels);
            slide.Width = S(150);
            slide.Margin = new Padding(S(8), S(4), 0, S(4));
            t.Controls.Add(slide, 1, 4);

            var hint = Theme.MutedLabel(
                "Arraste arquivos ou pastas para a lista. Formatos: JPG, PNG, BMP e GIF animado. " +
                "Clique duas vezes num arquivo para vê-lo no painel.", S(480));
            hint.Margin = new Padding(0, S(10), 0, 0);
            t.Controls.Add(hint, 0, 5);
            t.SetColumnSpan(hint, 2);

            Controls.Add(t);

            loading = true;
            name.Text = slot.Name;
            fit.SelectedIndex = slot.Fill ? 0 : 1;
            slide.SelectedIndex = NearestSlide(slot.SlideSeconds);
            RefreshList(-1);
            loading = false;

            name.TextChanged += (s, e) => { if (!loading) { slot.Name = name.Text; changed(); } };
            fit.SelectedIndexChanged += (s, e) => { if (!loading) { slot.Fill = fit.SelectedIndex == 0; changed(); } };
            slide.SelectedIndexChanged += (s, e) => { if (!loading) { slot.SlideSeconds = SlideOptions[slide.SelectedIndex]; changed(); } };
            list.DoubleClick += (s, e) => ShowSelected();
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
            list.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            list.DragDrop += (s, e) => AddPaths((string[])e.Data.GetData(DataFormats.FileDrop));
        }

        static int NearestSlide(int secs)
        {
            int best = 0;
            for (int i = 1; i < SlideOptions.Length; i++)
                if (Math.Abs(SlideOptions[i] - secs) < Math.Abs(SlideOptions[best] - secs)) best = i;
            return best;
        }

        Label Lbl(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Theme.Muted, Margin = new Padding(0, 0, S(4), 0) };
        }

        Button Btn(string text, bool primary, EventHandler onClick)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(S(84), S(30)), Margin = new Padding(0, 0, S(6), S(4)) };
            Theme.StyleButton(b, primary);
            b.Click += onClick;
            return b;
        }

        void DrawListItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= slot.Files.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(selected ? Theme.Accent : Theme.Field))
                e.Graphics.FillRectangle(bg, e.Bounds);

            string path = slot.Files[e.Index];
            bool missing = !File.Exists(path);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            var numRect = new Rectangle(e.Bounds.X + S(8), e.Bounds.Y, S(28), e.Bounds.Height);
            var textRect = new Rectangle(e.Bounds.X + S(36), e.Bounds.Y, e.Bounds.Width - S(44), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, (e.Index + 1) + ".", list.Font, numRect, selected ? Color.White : Theme.Muted, flags);
            TextRenderer.DrawText(e.Graphics, Path.GetFileName(path) + (missing ? "   (arquivo não encontrado)" : ""),
                list.Font, textRect, selected ? Color.White : missing ? Theme.Warn : Theme.Fg, flags);
        }

        void RefreshList(int select)
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var f in slot.Files) list.Items.Add(Path.GetFileName(f));
            list.EndUpdate();
            if (select >= 0 && select < list.Items.Count) list.SetSelected(select, true);
        }

        void AddDialog()
        {
            using (var d = new OpenFileDialog())
            {
                d.Title = "Escolha fotos ou GIFs para S" + slot.Button;
                d.Filter = "Imagens e GIFs|*.jpg;*.jpeg;*.png;*.bmp;*.gif|Todos os arquivos|*.*";
                d.Multiselect = true;
                d.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                if (d.ShowDialog(this) == DialogResult.OK) AddPaths(d.FileNames);
            }
        }

        void AddPaths(IEnumerable<string> paths)
        {
            var add = new List<string>();
            foreach (var p in paths)
            {
                if (Directory.Exists(p))
                    add.AddRange(Directory.GetFiles(p).Where(MediaItem.IsSupported).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
                else if (File.Exists(p) && MediaItem.IsSupported(p))
                    add.Add(p);
            }
            add = add.Where(p => !slot.Files.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
            if (add.Count == 0) return;

            int first = slot.Files.Count;
            slot.Files.AddRange(add);
            RefreshList(first);
            changed();
            showItem(first);
        }

        void RemoveSelected()
        {
            var idx = list.SelectedIndices.Cast<int>().OrderByDescending(i => i).ToList();
            if (idx.Count == 0) return;
            foreach (int i in idx) slot.Files.RemoveAt(i);
            RefreshList(Math.Min(idx.Last(), slot.Files.Count - 1));
            changed();
        }

        void MoveSelected(int delta)
        {
            if (list.SelectedIndices.Count != 1) return;
            int i = list.SelectedIndex, j = i + delta;
            if (j < 0 || j >= slot.Files.Count) return;
            var tmp = slot.Files[i];
            slot.Files[i] = slot.Files[j];
            slot.Files[j] = tmp;
            RefreshList(j);
            changed();
        }

        void ShowSelected()
        {
            showItem(list.SelectedIndex >= 0 ? list.SelectedIndex : 0);
        }
    }

    // ------------------------------------------- aba do S6: tocando agora
    sealed class NowPlayingPanel : UserControl
    {
        readonly FipApp app;
        readonly Label title = new Label(), artist = new Label(), album = new Label(), source = new Label();

        public NowPlayingPanel(FipApp app, Func<int, int> S)
        {
            this.app = app;
            BackColor = Theme.Surface;
            ForeColor = Theme.Fg;

            var t = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(S(16)) };
            t.Controls.Add(new Label { Text = "TOCANDO AGORA", AutoSize = true, ForeColor = Theme.Muted, Font = new Font(Font, FontStyle.Bold) });

            title.AutoSize = true;
            title.MaximumSize = new Size(S(500), 0);
            title.Font = new Font(Font.FontFamily, Font.Size + 6f, FontStyle.Bold);
            title.Margin = new Padding(0, S(10), 0, 0);
            artist.AutoSize = true;
            artist.MaximumSize = new Size(S(500), 0);
            artist.Font = new Font(Font.FontFamily, Font.Size + 2f);
            artist.Margin = new Padding(0, S(4), 0, 0);
            album.AutoSize = true;
            album.MaximumSize = new Size(S(500), 0);
            album.ForeColor = Theme.Muted;
            album.Margin = new Padding(0, S(2), 0, 0);
            source.AutoSize = true;
            source.ForeColor = Theme.Muted;
            source.Margin = new Padding(0, S(10), 0, S(14));
            t.Controls.Add(title);
            t.Controls.Add(artist);
            t.Controls.Add(album);
            t.Controls.Add(source);

            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            buttons.Controls.Add(Btn("Anterior", false, S, (s, e) => app.Music.Previous()));
            buttons.Controls.Add(Btn("Tocar / pausar", true, S, (s, e) => app.Music.TogglePlayPause()));
            buttons.Controls.Add(Btn("Próxima", false, S, (s, e) => app.Music.Next()));
            buttons.Controls.Add(Btn("Mostrar no painel", false, S, (s, e) => app.SetView(FipApp.MusicView)));
            t.Controls.Add(buttons);

            var hint = Theme.MutedLabel(
                "No painel aparece só a capa, centralizada, com as laterais desfocadas na cor predominante dela. " +
                "Apertar S6 de novo toca ou pausa; o knob direito troca de faixa. Funciona com o Spotify e com " +
                "outros players que aparecem no controle de mídia do Windows.", S(500));
            hint.Margin = new Padding(0, S(18), 0, 0);
            t.Controls.Add(hint);

            Controls.Add(t);
            RefreshInfo();
        }

        static Button Btn(string text, bool primary, Func<int, int> S, EventHandler onClick)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(S(90), S(32)), Margin = new Padding(0, 0, S(6), 0) };
            Theme.StyleButton(b, primary);
            b.Click += onClick;
            return b;
        }

        static void Set(Label l, string text)
        {
            if (l.Text != text) l.Text = text;
        }

        public void RefreshInfo()
        {
            var i = app.Music.Current;
            if (i == null)
            {
                Set(title, "Nada tocando");
                Set(artist, "Abra o Spotify (ou outro player) e dê play.");
                Set(album, "");
                Set(source, "");
                return;
            }
            Set(title, string.IsNullOrEmpty(i.Title) ? "Sem título" : i.Title);
            Set(artist, i.Artist);
            Set(album, i.Album);
            Set(source, i.App + "  ·  " + (i.Playing ? "tocando" : "pausado") + (i.HasArt ? "" : "  ·  sem capa"));
        }
    }

    // ------------------------------------------------------------ janela principal
    sealed class MainForm : Form
    {
        readonly FipApp app;
        readonly AppConfig config;
        readonly Action configChanged;
        readonly PictureBox preview = new PictureBox();
        readonly Label status = new Label();
        readonly Button[] viewButtons = new Button[FipApp.ViewCount];
        readonly Button[] tabButtons = new Button[3];
        readonly Control[] editors = new Control[3];
        NowPlayingPanel musicPanel;
        readonly DarkCheckBox startupBox = new DarkCheckBox();
        bool syncingStartup;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        long lastFrame = -1;
        int ticks, selectedTab = -1;
        public bool AllowClose;

        public MainForm(FipApp app, AppConfig config, Icon icon, Action configChanged, Action restore)
        {
            this.app = app;
            this.config = config;
            this.configChanged = configChanged;

            // DPI pela tela (CreateGraphics criaria a janela cedo demais para o tema da barra de título)
            float scale;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            Func<int, int> S = px => (int)Math.Round(px * scale);

            Text = "FIP Monitor";
            Icon = icon;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Fg;
            ClientSize = new Size(S(920), S(560));
            MinimumSize = new Size(S(840), S(520));
            Padding = new Padding(S(16));

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(root);

            var heading = new Font(Font.FontFamily, Font.Size + 1.5f, FontStyle.Bold);

            // ---- coluna esquerda: prévia e botões
            var left = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, S(20), 0) };
            left.Controls.Add(new Label { Text = "Painel ao vivo", Font = heading, AutoSize = true, Margin = new Padding(0, 0, 0, S(8)) });

            var frame = new Panel { Size = new Size(S(Renderer.W) + 2, S(Renderer.H) + 2), Padding = new Padding(1), BackColor = Theme.Border, Margin = new Padding(0, 0, 0, S(10)) };
            preview.Dock = DockStyle.Fill;
            preview.SizeMode = PictureBoxSizeMode.Zoom;
            preview.BackColor = Color.Black;
            frame.Controls.Add(preview);
            left.Controls.Add(frame);

            var grid = new TableLayoutPanel { ColumnCount = 3, RowCount = 2, AutoSize = true, Margin = new Padding(0) };
            int bw = (S(Renderer.W) + 2 - 2 * S(6)) / 3;
            for (int i = 0; i < FipApp.ViewCount; i++)
            {
                int n = i + 1;
                var b = new Button { Size = new Size(bw, S(32)), Margin = new Padding(0, 0, i % 3 == 2 ? 0 : S(6), S(6)) };
                Theme.StyleButton(b, false);
                b.Click += (s, e) => app.PressButton(n);
                viewButtons[i] = b;
                grid.Controls.Add(b, i % 3, i / 3);
            }
            left.Controls.Add(grid);

            status.AutoSize = true;
            status.MaximumSize = new Size(S(Renderer.W), 0);
            status.Margin = new Padding(0, S(8), 0, S(8));
            left.Controls.Add(status);

            left.Controls.Add(Theme.MutedLabel(
                "No painel: S1–S3 trocam as telas de métricas; S4 e S5 abrem as galerias " +
                "(apertar de novo passa para a próxima imagem); S6 mostra a capa do que está tocando " +
                "(apertar de novo toca/pausa). Knob esquerdo troca de tela; knob direito troca de " +
                "imagem ou de faixa.", S(Renderer.W)));
            root.Controls.Add(left, 0, 0);

            // ---- coluna direita: galerias e ações
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new Padding(0) };
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.Controls.Add(new Label { Text = "Botões S4, S5 e S6", Font = heading, AutoSize = true, Margin = new Padding(0, 0, 0, S(8)) }, 0, 0);

            // abas próprias (as nativas do Windows não aceitam tema escuro)
            var strip = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Padding = new Padding(0) };
            var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Margin = new Padding(0) };
            for (int k = 0; k < 3; k++)
            {
                int tab = k, button = AppConfig.FirstSlotButton + k;
                var tb = new Button { AutoSize = true, MinimumSize = new Size(S(118), S(34)), Margin = new Padding(0, 0, S(2), 0), FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, Cursor = Cursors.Hand };
                tb.FlatAppearance.BorderSize = 0;
                tb.Click += (s, e) => SelectTab(tab);
                tabButtons[k] = tb;
                strip.Controls.Add(tb);

                if (button <= AppConfig.LastSlotButton)
                    editors[k] = new SlotEditor(config.Slot(button), S, OnSlotChanged, i => app.ShowSlotItem(button, i));
                else
                    editors[k] = musicPanel = new NowPlayingPanel(app, S);
                editors[k].Dock = DockStyle.Fill;
                editors[k].Visible = false;
                host.Controls.Add(editors[k]);
            }
            right.Controls.Add(strip, 0, 1);
            right.Controls.Add(host, 0, 2);

            // barra de baixo: "iniciar com o Windows" à esquerda, botões à direita
            var bottomRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0, S(12), 0, 0) };
            bottomRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottomRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            startupBox.Text = "Iniciar com o Windows";
            startupBox.Font = Font;
            startupBox.Anchor = AnchorStyles.Left;
            startupBox.Margin = new Padding(0);
            new ToolTip().SetToolTip(startupBox, "Abre o FIP Monitor só no ícone da bandeja quando você entra no Windows.");
            startupBox.CheckedChanged += (s, e) => OnStartupToggled();
            bottomRow.Controls.Add(startupBox, 0, 0);

            var bottom = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            bottom.Controls.Add(MakeButton("Fechar", S, true, (s, e) => Hide()));
            bottom.Controls.Add(MakeButton("Restaurar painel ao padrão…", S, false, (s, e) => restore()));
            bottom.Controls.Add(MakeButton("Abrir pasta de logs", S, false, (s, e) => Process.Start("explorer.exe", "\"" + Log.Dir + "\"")));
            bottomRow.Controls.Add(bottom, 1, 0);
            right.Controls.Add(bottomRow, 0, 3);
            root.Controls.Add(right, 1, 0);

            timer.Interval = 100;
            timer.Tick += (s, e) => OnTick();
            VisibleChanged += (s, e) =>
            {
                app.PreviewEnabled = Visible;
                timer.Enabled = Visible;
                if (Visible)
                {
                    RefreshState();
                    SyncStartupBox();
                }
            };
            SelectTab(0);
            RefreshTitles();
        }

        // Mostra o estado real (pode ter sido mudado pelo Gerenciador de Tarefas) sem regravar nada.
        void SyncStartupBox()
        {
            syncingStartup = true;
            try { startupBox.Checked = Startup.IsEnabled(); }
            catch (Exception ex) { Log.W("não foi possível ler a inicialização: " + ex.Message); }
            finally { syncingStartup = false; }
        }

        void OnStartupToggled()
        {
            if (syncingStartup) return;
            try { Startup.Set(startupBox.Checked); }
            catch (Exception ex)
            {
                Log.W("não foi possível mudar a inicialização: " + ex.Message);
                MessageBox.Show("Não foi possível mudar a inicialização com o Windows:\n\n" + ex.Message,
                    "FIP Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                SyncStartupBox();
            }
        }

        static Button MakeButton(string text, Func<int, int> S, bool primary, EventHandler onClick)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(S(96), S(32)), Margin = new Padding(S(8), 0, 0, 0) };
            Theme.StyleButton(b, primary);
            b.Click += onClick;
            return b;
        }

        void SelectTab(int k)
        {
            if (k == selectedTab) return;
            selectedTab = k;
            for (int i = 0; i < 3; i++)
            {
                bool on = i == k;
                editors[i].Visible = on;
                tabButtons[i].BackColor = on ? Theme.Surface : Theme.Bg;
                tabButtons[i].ForeColor = on ? Theme.Fg : Theme.Muted;
                tabButtons[i].FlatAppearance.MouseOverBackColor = on ? Theme.Surface : Theme.Field;
                tabButtons[i].FlatAppearance.MouseDownBackColor = Theme.Surface;
            }
        }

        void OnSlotChanged()
        {
            configChanged();
            RefreshTitles();
        }

        void RefreshTitles()
        {
            for (int b = AppConfig.FirstSlotButton; b <= AppConfig.LastSlotButton; b++)
            {
                var s = config.Slot(b);
                tabButtons[b - AppConfig.FirstSlotButton].Text = "S" + s.Button +
                    (string.IsNullOrWhiteSpace(s.Name) ? "" : " · " + s.DisplayName()) + "  (" + s.Files.Count + ")";
            }
            tabButtons[2].Text = "S6 · Tocando agora";

            string[] fixedNames = { "Geral", "CPU", "GPU" };
            for (int i = 0; i < FipApp.ViewCount; i++)
            {
                string label;
                if (i < 3) label = fixedNames[i];
                else if (i == FipApp.MusicView) label = "Tocando";
                else
                {
                    label = config.Slot(i + 1).DisplayName();
                    if (label == "S" + (i + 1)) label = "Galeria";
                }
                viewButtons[i].Text = "S" + (i + 1) + " · " + label;
            }
        }

        void OnTick()
        {
            var b = app.TakePreview(ref lastFrame);
            if (b != null)
            {
                var old = preview.Image;
                preview.Image = b;
                if (old != null) old.Dispose();
            }
            if (++ticks % 5 == 0)
            {
                RefreshState();
                musicPanel.RefreshInfo();
            }
        }

        void RefreshState()
        {
            int n = app.DeviceCount;
            string dev = n == 0 ? "○  Nenhum FIP conectado" : n == 1 ? "●  FIP conectado" : "●  " + n + " FIPs conectados";
            if (n > 0 && !app.AnyPageActive) dev += " (outra página está ativa no painel)";
            status.Text = dev + "\r\n" + (app.AfterburnerOk ? "●  Afterburner: OK" : "○  Afterburner não encontrado — abra o MSI Afterburner");
            status.ForeColor = n > 0 && app.AfterburnerOk ? Theme.Fg : Theme.Warn;

            int v = app.CurrentView;
            for (int i = 0; i < viewButtons.Length; i++) Theme.SetButtonState(viewButtons[i], i == v);
            if (v >= 3 && !ContainsFocus) SelectTab(v - 3);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(Handle);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                if (preview.Image != null) preview.Image.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // ------------------------------------- serviço Logitech DirectOutput
    static class PanelService
    {
        public static string FindName()
        {
            try
            {
                foreach (var sc in System.ServiceProcess.ServiceController.GetServices())
                {
                    using (sc)
                    {
                        if (sc.ServiceName.Equals("SaiDOutput", StringComparison.OrdinalIgnoreCase) ||
                            sc.DisplayName.IndexOf("DirectOutput", StringComparison.OrdinalIgnoreCase) >= 0)
                            return sc.ServiceName;
                    }
                }
            }
            catch { }
            return "SaiDOutput";
        }

        // Reinicia o serviço com elevação (o Windows mostra o UAC). Retorna null se deu certo.
        public static string RestartElevated()
        {
            string name = FindName();
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Restart-Service -Name '" + name +
                "' -Force -ErrorAction Stop\"");
            psi.Verb = "runas";
            psi.UseShellExecute = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            try
            {
                using (var p = Process.Start(psi))
                {
                    if (!p.WaitForExit(60000)) return "tempo esgotado ao reiniciar o serviço";
                    Log.W("Restart-Service {0} terminou com código {1}", name, p.ExitCode);
                    return p.ExitCode == 0 ? null : "Restart-Service terminou com código " + p.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.W("reinício do serviço não executado: " + ex.Message);
                return ex.NativeErrorCode == 1223 ? "permissão de administrador negada" : ex.Message;
            }
        }
    }

    // ----------------------------------------------------- ícone na bandeja
    sealed class TrayContext : ApplicationContext
    {
        readonly FipApp app;
        readonly AppConfig config;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly ToolStripMenuItem status = new ToolStripMenuItem();
        readonly WindowsFormsSynchronizationContext ui;
        readonly EventWaitHandle restoreSignal;
        readonly RegisteredWaitHandle restoreWait;
        readonly Icon icon;
        MainForm form;
        bool exiting;

        public TrayContext(FipApp app, AppConfig config, bool showWindow)
        {
            this.app = app;
            this.config = config;
            ui = new WindowsFormsSynchronizationContext();

            menu.Renderer = new DarkMenuRenderer();
            menu.BackColor = Theme.Surface;
            menu.ForeColor = Theme.Fg;
            menu.ShowImageMargin = false;
            var open = new ToolStripMenuItem("Abrir FIP Monitor", null, (s, e) => ShowWindow());
            open.Font = new Font(menu.Font, FontStyle.Bold);
            menu.Items.Add(open);
            status.Enabled = false;
            menu.Items.Add(status);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Restaurar painel ao padrão de fábrica…", null, (s, e) => Restore());
            menu.Items.Add("Sair", null, (s, e) => Quit());

            icon = MakeIcon();
            tray.Icon = icon;
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
            tray.Visible = true;

            app.StateChanged += (s, e) => ui.Post(_ => RefreshMenu(), null);
            RefreshMenu();

            // permite que "FipMonitor.exe --restaurar" peça a esta instância para liberar o painel
            restoreSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.RestoreEventName);
            restoreWait = ThreadPool.RegisterWaitForSingleObject(restoreSignal,
                (st, timedOut) => ui.Post(_ => Quit(), null), null, Timeout.Infinite, true);

            // uma segunda execução do .exe só pede para abrir a janela desta
            Program.ShowSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
            ThreadPool.RegisterWaitForSingleObject(Program.ShowSignal,
                (st, timedOut) => ui.Post(_ => ShowWindow(), null), null, Timeout.Infinite, false);

            if (showWindow) ShowWindow();
        }

        void ShowWindow()
        {
            if (exiting) return;
            if (form == null || form.IsDisposed)
                form = new MainForm(app, config, icon, OnConfigChanged, Restore);
            form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
        }

        void OnConfigChanged()
        {
            app.ApplyConfig(config.Clone());
            config.Save();
        }

        void RefreshMenu()
        {
            if (exiting) return;
            int n = app.DeviceCount;
            status.Text = n == 0 ? "Nenhum FIP conectado" : n == 1 ? "1 FIP conectado" : n + " FIPs conectados";
            tray.Text = "FIP Monitor – " + status.Text;
        }

        void Restore()
        {
            var r = MessageBox.Show(
                "Isto vai:\n\n" +
                "• apagar os LEDs e remover a página do FIP Monitor do painel;\n" +
                "• reiniciar o serviço Logitech DirectOutput (o Windows vai pedir permissão de administrador). " +
                "Isso limpa as páginas de qualquer programa e volta o FIP à tela padrão do driver;\n" +
                "• fechar o FIP Monitor.\n\nSuas galerias continuam salvas. Continuar?",
                "Restaurar painel", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;

            if (form != null) form.Hide();
            app.Shutdown();
            string err = PanelService.RestartElevated();
            MessageBox.Show(err == null
                    ? "Painel restaurado: o serviço DirectOutput foi reiniciado e o FIP voltou à tela padrão."
                    : "O FIP Monitor liberou o painel, mas o serviço não foi reiniciado (" + err + ").",
                "Restaurar painel", MessageBoxButtons.OK,
                err == null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            Quit();
        }

        void Quit()
        {
            if (exiting) return;
            exiting = true;
            config.LastView = app.CurrentView;
            config.Save();
            if (form != null && !form.IsDisposed)
            {
                form.AllowClose = true;
                form.Close();
                form.Dispose();
            }
            app.Shutdown();
            restoreWait.Unregister(null);
            restoreSignal.Dispose();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            icon.Dispose();
            ExitThread();
        }

        static Icon MakeIcon()
        {
            using (var b = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Transparent);
                    using (var bg = new SolidBrush(Color.FromArgb(22, 27, 34))) g.FillRectangle(bg, 1, 1, 30, 30);
                    using (var c = new SolidBrush(Renderer.CpuColor))
                    {
                        g.FillRectangle(c, 6, 17, 6, 10);
                        g.FillRectangle(c, 13, 8, 6, 19);
                    }
                    using (var c = new SolidBrush(Renderer.GpuColor)) g.FillRectangle(c, 20, 12, 6, 15);
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }
    }
}

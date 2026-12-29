// FIP Monitor - iniciar com o Windows e o checkbox escuro da janela.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FipMonitor
{
    // Usa a mesma entrada que o Gerenciador de Tarefas mostra na aba "Aplicativos de inicialização":
    // HKCU\...\Run (só para o seu usuário, não precisa de administrador).
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        const string Name = "FIP Monitor";

        // Ao entrar no Windows, abre só no ícone da bandeja.
        static string Command { get { return "\"" + Application.ExecutablePath + "\" --minimizado"; } }

        public static bool IsEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                if (k == null || k.GetValue(Name) == null) return false;

            // se foi desativado pelo Gerenciador de Tarefas, o Windows marca isso aqui (primeiro byte ímpar)
            using (var a = Registry.CurrentUser.OpenSubKey(ApprovedKey))
            {
                var d = a == null ? null : a.GetValue(Name) as byte[];
                if (d != null && d.Length > 0 && (d[0] & 1) == 1) return false;
            }
            return true;
        }

        public static void Set(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(Name, Command);
                else k.DeleteValue(Name, false);
            }
            // limpa uma eventual desativação feita pelo Gerenciador de Tarefas
            using (var a = Registry.CurrentUser.OpenSubKey(ApprovedKey, true))
                if (a != null) a.DeleteValue(Name, false);
            Log.W(on ? "iniciar com o Windows: ligado ({0})" : "iniciar com o Windows: desligado", Command);
        }

        // Se o .exe mudou de lugar, atualiza o caminho registrado.
        public static void RefreshPath()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k == null) return;
                var v = k.GetValue(Name) as string;
                if (v != null && v != Command)
                {
                    k.SetValue(Name, Command);
                    Log.W("iniciar com o Windows: caminho atualizado para {0}", Command);
                }
            }
        }
    }

    // Checkbox desenhado à mão (o nativo do Windows não fica escuro no WinForms).
    sealed class DarkCheckBox : Control
    {
        bool isChecked, hover;
        public event EventHandler CheckedChanged;

        public DarkCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            AutoSize = true;
            Cursor = Cursors.Hand;
            ForeColor = Theme.Fg;
            BackColor = Theme.Bg;
        }

        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                Invalidate();
                var h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        int Box { get { return Font.Height - 1; } }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var t = TextRenderer.MeasureText(Text, Font);
            return new Size(Box + 8 + t.Width + 2, Math.Max(Box, t.Height) + 6);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (AutoSize) Size = GetPreferredSize(Size.Empty);
            Invalidate();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (AutoSize) Size = GetPreferredSize(Size.Empty);
        }

        protected override void OnClick(EventArgs e)
        {
            Focus();
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int b = Box;
            var r = new Rectangle(1, (Height - b) / 2, b - 1, b - 1);
            using (var fill = new SolidBrush(isChecked ? Theme.Accent : Theme.Field)) g.FillRectangle(fill, r);
            using (var pen = new Pen(isChecked ? Theme.Accent : hover || Focused ? Theme.Muted : Theme.Border)) g.DrawRectangle(pen, r);
            if (isChecked)
                using (var pen = new Pen(Color.White, Math.Max(2f, b / 8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[]
                    {
                        new PointF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.52f),
                        new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.72f),
                        new PointF(r.X + r.Width * 0.78f, r.Y + r.Height * 0.30f)
                    });

            var textRect = new Rectangle(b + 8, 0, Width - b - 8, Height);
            TextRenderer.DrawText(g, Text, Font, textRect, ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        }
    }
}

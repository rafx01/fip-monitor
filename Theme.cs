// FIP Monitor - tema escuro da janela e do menu da bandeja.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace FipMonitor
{
    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(22, 24, 29);
        public static readonly Color Surface = Color.FromArgb(31, 34, 40);
        public static readonly Color Field = Color.FromArgb(40, 44, 52);
        public static readonly Color Hover = Color.FromArgb(54, 59, 69);
        public static readonly Color Border = Color.FromArgb(62, 67, 78);
        public static readonly Color Fg = Color.FromArgb(230, 237, 243);
        public static readonly Color Muted = Color.FromArgb(145, 153, 163);
        public static readonly Color Accent = Color.FromArgb(47, 129, 247);
        public static readonly Color AccentHover = Color.FromArgb(76, 148, 250);
        public static readonly Color Warn = Color.FromArgb(230, 170, 40);

        // Barra de título escura (Windows 10 20H1+ usa o atributo 20; versões anteriores, 19).
        public static void DarkTitleBar(IntPtr hwnd)
        {
            int on = 1;
            if (Native.DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0)
                Native.DwmSetWindowAttribute(hwnd, 19, ref on, 4);
        }

        // Barras de rolagem e partes nativas no estilo escuro do Explorer.
        public static void DarkNative(Control c, string theme)
        {
            if (c.IsHandleCreated) Native.SetWindowTheme(c.Handle, theme, null);
            c.HandleCreated += (s, e) => Native.SetWindowTheme(c.Handle, theme, null);
        }

        public static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            b.FlatAppearance.BorderSize = 1;
            SetButtonState(b, primary);
        }

        public static void SetButtonState(Button b, bool primary)
        {
            b.BackColor = primary ? Accent : Field;
            b.ForeColor = primary ? Color.White : Fg;
            b.FlatAppearance.BorderColor = primary ? Accent : Border;
            b.FlatAppearance.MouseOverBackColor = primary ? AccentHover : Hover;
            b.FlatAppearance.MouseDownBackColor = primary ? Accent : Border;
        }

        public static void StyleText(TextBox t)
        {
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Field;
            t.ForeColor = Fg;
        }

        public static void StyleCombo(ComboBox c)
        {
            // estilo padrão + tema "DarkMode_CFD": o próprio Windows desenha a caixa e a seta no modo escuro
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Standard;
            c.BackColor = Field;
            c.ForeColor = Fg;
            DarkNative(c, "DarkMode_CFD");
        }

        public static Label MutedLabel(string text, int maxWidth)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Muted, MaximumSize = new Size(maxWidth, 0) };
        }
    }

    // Menu da bandeja escuro.
    sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Fg : Theme.Muted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Fg;
            base.OnRenderArrow(e);
        }

        sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Surface; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Surface; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Surface; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Surface; } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color MenuItemBorder { get { return Theme.Hover; } }
            public override Color MenuItemSelected { get { return Theme.Hover; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
            public override Color SeparatorDark { get { return Theme.Border; } }
            public override Color SeparatorLight { get { return Theme.Surface; } }
        }
    }
}

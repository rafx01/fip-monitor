// FIP Monitor - desenho das telas de métricas (320x240).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;

namespace FipMonitor
{
    enum View { Geral = 0, Cpu = 1, Gpu = 2 }

    sealed class Renderer : IDisposable
    {
        public const int W = 320, H = 240;
        static readonly CultureInfo Pt = new CultureInfo("pt-BR");
        static readonly string[] ViewNames = { "GERAL", "CPU", "GPU" };
        static readonly StringFormat Typo = StringFormat.GenericTypographic;

        static readonly Color Bg = Color.FromArgb(10, 13, 18);
        static readonly Color Panel = Color.FromArgb(22, 27, 34);
        static readonly Color Track = Color.FromArgb(44, 51, 61);
        static readonly Color Fg = Color.FromArgb(230, 237, 243);
        static readonly Color Muted = Color.FromArgb(139, 148, 158);
        static readonly Color GridC = Color.FromArgb(38, 45, 55);
        public static readonly Color CpuColor = Color.FromArgb(79, 195, 247);
        public static readonly Color GpuColor = Color.FromArgb(255, 112, 67);
        static readonly Color Ok = Color.FromArgb(63, 185, 80);
        static readonly Color Warn = Color.FromArgb(230, 170, 40);
        static readonly Color Hot = Color.FromArgb(248, 81, 73);

        readonly Bitmap bmp = new Bitmap(W, H, PixelFormat.Format24bppRgb);
        readonly Font fHeader = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fLabel = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
        readonly Font fLabelBold = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fValue = new Font("Segoe UI Semibold", 15f, FontStyle.Regular, GraphicsUnit.Pixel);
        readonly Font fUnit = new Font("Segoe UI", 15f, FontStyle.Regular, GraphicsUnit.Pixel);
        readonly Font fBig = new Font("Segoe UI Semibold", 36f, FontStyle.Regular, GraphicsUnit.Pixel);

        // Devolve o bitmap interno (reaproveitado a cada chamada).
        public Bitmap Draw(View view, Snapshot s, History h)
        {
            using (var g = Begin())
            {
                Color c = view == View.Cpu ? CpuColor : view == View.Gpu ? GpuColor : Fg;
                Header(g, ViewNames[(int)view], c);
                if (s == null || !s.AfterburnerOk) NoAfterburner(g, s);
                else if (view == View.Geral) Overview(g, s);
                else Detail(g, s, h, view == View.Cpu);
            }
            return bmp;
        }

        // Tela de aviso genérica (galeria vazia, arquivo com erro...).
        public Bitmap DrawMessage(string tag, Color tagColor, string title, Color titleColor, params string[] lines)
        {
            using (var g = Begin())
            {
                Header(g, tag, tagColor);
                Center(g, title, fValue, titleColor, 78);
                for (int i = 0; i < lines.Length; i++) Center(g, lines[i], fLabel, Muted, 106 + i * 17);
            }
            return bmp;
        }

        public Bitmap DrawEmptySlot(int button)
        {
            return DrawMessage("S" + button, Fg, "Nenhuma imagem em S" + button, Warn,
                "Clique no ícone do FIP Monitor na bandeja", "e adicione fotos ou GIFs a este botão.");
        }

        public Bitmap DrawFileError(string fileName, string reason)
        {
            return DrawMessage("ERRO", Hot, "Não foi possível abrir", Hot, Ellipsis(fileName, 44), reason);
        }

        Graphics Begin()
        {
            var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Bg);
            return g;
        }

        // Converte para o formato do SDK: pixels de um BMP 24 bits (BGR, linhas de baixo para cima).
        public static byte[] ToFipBuffer(Bitmap b)
        {
            const int stride = W * 3;
            var buf = new byte[stride * H];
            var data = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                for (int y = 0; y < H; y++)
                    Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), buf, (H - 1 - y) * stride, stride);
            }
            finally { b.UnlockBits(data); }
            return buf;
        }

        void Header(Graphics g, string name, Color c)
        {
            Text(g, "FIP MONITOR", fHeader, Muted, 8, 4);
            Text(g, name, fHeader, c, 8 + TextW(g, "FIP MONITOR", fHeader) + 10, 4);
            Right(g, DateTime.Now.ToString("HH:mm"), fHeader, Fg, W - 8, 4);
            using (var p = new Pen(GridC)) g.DrawLine(p, 0, 22, W, 22);
        }

        void Overview(Graphics g, Snapshot s)
        {
            Card(g, 6, 27, 151, 120, "CPU", CpuColor, s.CpuTemp, s.CpuUse,
                Num(s.CpuClock, "0", " MHz") + "  ·  " + Num(s.CpuPower, "0", " W"));
            Card(g, 163, 27, 151, 120, "GPU", GpuColor, s.GpuTemp, s.GpuUse,
                Num(s.GpuClock, "0", " MHz") + "  ·  " + Num(s.GpuPower, "0", " W"));

            Fill(g, Panel, 6, 152, 308, 83);
            Row(g, 6, 156, 308, "RAM", Gb(s.RamUsedGb) + " / " + Gb(s.RamTotalGb) + " GB", s.RamLoad, CpuColor);
            Row(g, 6, 182, 308, "VRAM GPU", Gb(s.VramUsedMb / 1024.0) + " / " + Gb(s.VramTotalMb / 1024.0) + " GB",
                Pct(s.VramUsedMb, s.VramTotalMb), GpuColor);
            Row(g, 6, 208, 308, "Fan GPU", Num(s.FanPct, "0", "%") + "  ·  " + Num(s.FanRpm, "0", " rpm"),
                s.FanPct, GpuColor);
        }

        void Card(Graphics g, int x, int y, int w, int h, string title, Color accent, float temp, float use, string foot)
        {
            Fill(g, Panel, x, y, w, h);
            Fill(g, accent, x, y, 3, h);
            Text(g, title, fLabelBold, accent, x + 10, y + 6);

            Color tc = TempColor(temp);
            string t = Num(temp, "0", "");
            Text(g, t, fBig, tc, x + 8, y + 20);
            Text(g, "°C", fUnit, tc, x + 12 + TextW(g, t, fBig), y + 30);

            Text(g, "Uso", fLabel, Muted, x + 10, y + 68);
            Right(g, Num(use, "0", "%"), fValue, Fg, x + w - 10, y + 65);
            Bar(g, x + 10, y + 86, w - 20, 7, use, accent);
            Text(g, foot, fLabel, Muted, x + 10, y + 100);
        }

        void Row(Graphics g, int x, int y, int w, string label, string value, float pct, Color c)
        {
            Text(g, label, fLabel, Muted, x + 10, y);
            Right(g, value, fLabelBold, Fg, x + w - 10, y - 1);
            Bar(g, x + 10, y + 17, w - 20, 5, pct, c);
        }

        void Detail(Graphics g, Snapshot s, History h, bool cpu)
        {
            Color accent = cpu ? CpuColor : GpuColor;
            float temp = cpu ? s.CpuTemp : s.GpuTemp;
            float use = cpu ? s.CpuUse : s.GpuUse;

            Text(g, "TEMPERATURA", fLabel, Muted, 10, 28);
            Text(g, "USO", fLabel, Muted, 172, 28);
            Color tc = TempColor(temp);
            string t = Num(temp, "0", ""), u = Num(use, "0", "");
            Text(g, t, fBig, tc, 8, 40);
            Text(g, "°C", fUnit, tc, 12 + TextW(g, t, fBig), 50);
            Text(g, u, fBig, Fg, 170, 40);
            Text(g, "%", fUnit, Fg, 174 + TextW(g, u, fBig), 50);

            var gr = new Rectangle(6, 88, 308, 104);
            Fill(g, Panel, gr.X, gr.Y, gr.Width, gr.Height);
            using (var p = new Pen(GridC))
                for (int i = 1; i < 4; i++)
                {
                    int yy = gr.Bottom - gr.Height * i / 4;
                    g.DrawLine(p, gr.Left + 2, yy, gr.Right - 2, yy);
                }
            Series(g, gr, cpu ? h.CpuUse : h.GpuUse, Color.FromArgb(170, Fg), 1.5f);
            Series(g, gr, cpu ? h.CpuTemp : h.GpuTemp, accent, 2f);
            Text(g, "— temp. °C", fLabel, accent, gr.X + 6, gr.Y + 3);
            Text(g, "— uso %", fLabel, Fg, gr.X + 80, gr.Y + 3);
            Right(g, "últimos 2 min · 0–100", fLabel, Muted, gr.Right - 6, gr.Y + 3);

            string[] labels, values;
            if (cpu)
            {
                labels = new[] { "Clock", "Potência", "RAM" };
                values = new[] { Num(s.CpuClock, "0", " MHz"), Num(s.CpuPower, "0", " W"), Gb(s.RamUsedGb) + " GB" };
            }
            else
            {
                labels = new[] { "Clock", "Potência", "Fan", "VRAM" };
                values = new[] { Num(s.GpuClock, "0", " MHz"), Num(s.GpuPower, "0", " W"),
                                 Num(s.FanRpm, "0", " rpm"), Gb(s.VramUsedMb / 1024.0) + " GB" };
            }
            float colW = 308f / labels.Length;
            for (int i = 0; i < labels.Length; i++)
            {
                Text(g, labels[i], fLabel, Muted, 10 + i * colW, 198);
                Text(g, values[i], fValue, Fg, 10 + i * colW, 213);
            }
        }

        void NoAfterburner(Graphics g, Snapshot s)
        {
            Center(g, "MSI Afterburner não encontrado", fValue, Warn, 70);
            Center(g, "Abra o Afterburner para ver a", fLabel, Muted, 96);
            Center(g, "temperatura e o uso de CPU e GPU.", fLabel, Muted, 112);
            if (s != null)
            {
                Fill(g, Panel, 6, 196, 308, 36);
                Row(g, 6, 202, 308, "RAM", Gb(s.RamUsedGb) + " / " + Gb(s.RamTotalGb) + " GB", s.RamLoad, CpuColor);
            }
        }

        // ----------------------------------------------------- utilitários
        static void Series(Graphics g, Rectangle r, float[] data, Color c, float width)
        {
            int n = data.Length;
            var pts = new List<PointF>();
            using (var pen = new Pen(c, width) { LineJoin = LineJoin.Round })
            {
                for (int i = 0; i < n; i++)
                {
                    float v = data[i];
                    if (float.IsNaN(v)) { Flush(g, pen, pts); continue; }
                    float x = r.Left + 3 + (r.Width - 6) * i / (float)(n - 1);
                    float y = r.Bottom - 3 - (r.Height - 6) * Clamp01(v / 100f);
                    pts.Add(new PointF(x, y));
                }
                Flush(g, pen, pts);
            }
        }

        static void Flush(Graphics g, Pen p, List<PointF> pts)
        {
            if (pts.Count >= 2) g.DrawLines(p, pts.ToArray());
            pts.Clear();
        }

        static void Bar(Graphics g, int x, int y, int w, int h, float pct, Color c)
        {
            Fill(g, Track, x, y, w, h);
            if (!float.IsNaN(pct)) Fill(g, c, x, y, (int)Math.Round(w * Clamp01(pct / 100f)), h);
        }

        static void Fill(Graphics g, Color c, int x, int y, int w, int h)
        {
            if (w <= 0 || h <= 0) return;
            using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y, w, h);
        }

        static void Text(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y, Typo);
        }

        static void Right(Graphics g, string s, Font f, Color c, float right, float y)
        {
            Text(g, s, f, c, right - TextW(g, s, f), y);
        }

        static void Center(Graphics g, string s, Font f, Color c, float y)
        {
            Text(g, s, f, c, (W - TextW(g, s, f)) / 2f, y);
        }

        static float TextW(Graphics g, string s, Font f)
        {
            return g.MeasureString(s, f, PointF.Empty, Typo).Width;
        }

        static string Ellipsis(string s, int max)
        {
            return s == null || s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        static Color TempColor(float t)
        {
            if (float.IsNaN(t)) return Muted;
            if (t < 70) return Ok;
            if (t < 85) return Warn;
            return Hot;
        }

        static float Clamp01(float v)
        {
            if (float.IsNaN(v) || v < 0) return 0;
            return v > 1 ? 1 : v;
        }

        static float Pct(float used, float total)
        {
            return (float.IsNaN(used) || float.IsNaN(total) || total <= 0) ? float.NaN : used / total * 100f;
        }

        static string Num(float v, string fmt, string unit)
        {
            return float.IsNaN(v) ? "--" + unit : v.ToString(fmt, Pt) + unit;
        }

        static string Gb(double v)
        {
            return double.IsNaN(v) ? "--" : v.ToString("0.0", Pt);
        }

        public void Dispose()
        {
            bmp.Dispose();
            fHeader.Dispose(); fLabel.Dispose(); fLabelBold.Dispose();
            fValue.Dispose(); fUnit.Dispose(); fBig.Dispose();
        }
    }
}

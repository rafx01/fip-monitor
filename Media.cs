// FIP Monitor - fotos e GIFs animados nas galerias S4..S6.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;

namespace FipMonitor
{
    // Uma imagem já redimensionada para 320x240; GIFs viram uma lista de quadros com a duração de cada um.
    sealed class MediaItem : IDisposable
    {
        const int MaxFrames = 300; // ~69 MB no máximo; GIFs maiores pulam quadros
        public static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif" };

        readonly List<Bitmap> frames = new List<Bitmap>();
        readonly List<int> delays = new List<int>();

        public int FrameCount { get { return frames.Count; } }
        public Bitmap Frame(int i) { return frames[i]; }
        public int DelayMs(int i) { return delays[i]; }

        public static bool IsSupported(string path)
        {
            return Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        public static MediaItem Load(string path, bool fill, Renderer errorRenderer)
        {
            var m = new MediaItem();
            try
            {
                using (var ms = new MemoryStream(File.ReadAllBytes(path)))
                using (var img = Image.FromStream(ms))
                {
                    bool animated = img.FrameDimensionsList.Contains(FrameDimension.Time.Guid);
                    int count = animated ? img.GetFrameCount(FrameDimension.Time) : 1;
                    if (count <= 1) animated = false;
                    int[] d = animated ? GifDelays(img, count) : null;
                    if (!animated) ApplyExifOrientation(img);

                    int step = Math.Max(1, (int)Math.Ceiling(count / (double)MaxFrames));
                    for (int i = 0; i < count; i += step)
                    {
                        if (animated) img.SelectActiveFrame(FrameDimension.Time, i);
                        m.frames.Add(Scale(img, fill));
                        int total = 0;
                        if (animated) for (int k = i; k < Math.Min(count, i + step); k++) total += d[k];
                        m.delays.Add(total);
                    }
                }
                Log.W("carregado {0}: {1} quadro(s)", Path.GetFileName(path), m.FrameCount);
            }
            catch (Exception ex)
            {
                Log.W("não foi possível abrir {0}: {1}", path, ex.Message);
                m.Dispose();
                m = new MediaItem();
                string reason = ex is FileNotFoundException || ex is DirectoryNotFoundException
                    ? "Arquivo não encontrado." : "Formato não suportado ou arquivo corrompido.";
                m.frames.Add((Bitmap)errorRenderer.DrawFileError(Path.GetFileName(path), reason).Clone());
                m.delays.Add(0);
            }
            return m;
        }

        // Duração de cada quadro (propriedade 0x5100, em centésimos de segundo).
        // Valores 0 ou 1 viram 100 ms, como fazem os navegadores.
        static int[] GifDelays(Image img, int count)
        {
            var res = new int[count];
            for (int i = 0; i < count; i++) res[i] = 100;
            try
            {
                var p = img.GetPropertyItem(0x5100);
                for (int i = 0; i < count && i * 4 + 3 < p.Value.Length; i++)
                {
                    int cs = BitConverter.ToInt32(p.Value, i * 4);
                    res[i] = cs <= 1 ? 100 : cs * 10;
                }
            }
            catch { }
            return res;
        }

        // Fotos de celular guardam a rotação no EXIF (tag 0x0112).
        static void ApplyExifOrientation(Image img)
        {
            if (Array.IndexOf(img.PropertyIdList, 0x0112) < 0) return;
            RotateFlipType t;
            switch (img.GetPropertyItem(0x0112).Value[0])
            {
                case 2: t = RotateFlipType.RotateNoneFlipX; break;
                case 3: t = RotateFlipType.Rotate180FlipNone; break;
                case 4: t = RotateFlipType.Rotate180FlipX; break;
                case 5: t = RotateFlipType.Rotate90FlipX; break;
                case 6: t = RotateFlipType.Rotate90FlipNone; break;
                case 7: t = RotateFlipType.Rotate270FlipX; break;
                case 8: t = RotateFlipType.Rotate270FlipNone; break;
                default: return;
            }
            img.RotateFlip(t);
        }

        static Bitmap Scale(Image img, bool fill)
        {
            var b = new Bitmap(Renderer.W, Renderer.H, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b))
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.Clear(Color.Black);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                float sx = Renderer.W / (float)img.Width, sy = Renderer.H / (float)img.Height;
                float s = fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
                float w = img.Width * s, h = img.Height * s;
                var dest = new Rectangle((int)Math.Round((Renderer.W - w) / 2), (int)Math.Round((Renderer.H - h) / 2),
                                         (int)Math.Round(w), (int)Math.Round(h));
                g.DrawImage(img, dest, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
            }
            return b;
        }

        public void Dispose()
        {
            foreach (var f in frames) f.Dispose();
            frames.Clear();
            delays.Clear();
        }
    }

    // Controla qual imagem de cada galeria está na tela, a animação dos GIFs e a troca automática.
    // Tick/Release rodam só na thread de desenho; SetIndex/Step/ShowOverlay/Invalidate podem vir de qualquer thread.
    sealed class MediaPlayer : IDisposable
    {
        const int Slots = 3;
        readonly object mlock = new object();
        readonly int[] index = new int[Slots];
        DateTime overlayUntil = DateTime.MinValue;
        bool invalidated;

        MediaItem item;
        string itemKey;
        int shownSlot = -1, frame;
        DateTime nextFrameAt, nextSlideAt;
        bool overlayShown;
        readonly Bitmap canvas = new Bitmap(Renderer.W, Renderer.H, PixelFormat.Format24bppRgb);
        readonly Font overlayFont = new Font("Segoe UI Semibold", 13f, FontStyle.Regular, GraphicsUnit.Pixel);

        public void SetIndex(int slot, int i)
        {
            lock (mlock) { index[slot] = i; overlayUntil = DateTime.UtcNow.AddSeconds(2); }
        }

        public void Step(int slot, int delta)
        {
            lock (mlock) { index[slot] += delta; overlayUntil = DateTime.UtcNow.AddSeconds(2); }
        }

        public void ShowOverlay()
        {
            lock (mlock) overlayUntil = DateTime.UtcNow.AddSeconds(2);
        }

        public void Invalidate()
        {
            lock (mlock) invalidated = true;
        }

        // Libera a imagem atual (chamado ao sair das galerias).
        public void Release()
        {
            if (item == null) return;
            item.Dispose();
            item = null;
            itemKey = null;
            shownSlot = -1;
        }

        // Devolve o quadro a mostrar, ou null se nada mudou. wakeAt = quando chamar de novo.
        public Bitmap Tick(int slot, SlotConfig cfg, DateTime now, bool force, Renderer r, out DateTime wakeAt)
        {
            wakeAt = DateTime.MaxValue;
            int n = cfg == null ? 0 : cfg.Files.Count;
            if (n == 0)
            {
                Release();
                return force ? r.DrawEmptySlot(slot + AppConfig.FirstSlotButton) : null;
            }

            int idx;
            DateTime ovl;
            bool inv;
            lock (mlock)
            {
                index[slot] = ((index[slot] % n) + n) % n;
                idx = index[slot];
                ovl = overlayUntil;
                inv = invalidated;
                invalidated = false;
            }

            bool slideshow = cfg.SlideSeconds > 0 && n > 1;
            string key = cfg.Files[idx] + "|" + cfg.Fill;
            bool changed = force;
            if (inv || item == null || key != itemKey || shownSlot != slot)
            {
                Release();
                item = MediaItem.Load(cfg.Files[idx], cfg.Fill, r);
                itemKey = key;
                shownSlot = slot;
                frame = 0;
                nextFrameAt = now.AddMilliseconds(item.DelayMs(0));
                nextSlideAt = now.AddSeconds(cfg.SlideSeconds);
                changed = true;
            }

            if (slideshow && now >= nextSlideAt)
            {
                nextSlideAt = now.AddSeconds(cfg.SlideSeconds);
                lock (mlock) index[slot] = idx + 1;
                return Tick(slot, cfg, now, true, r, out wakeAt);
            }

            if (item.FrameCount > 1)
            {
                if (now >= nextFrameAt)
                {
                    frame = (frame + 1) % item.FrameCount;
                    nextFrameAt = nextFrameAt.AddMilliseconds(item.DelayMs(frame));
                    if (nextFrameAt < now) nextFrameAt = now.AddMilliseconds(item.DelayMs(frame)); // atrasou: ressincroniza
                    changed = true;
                }
                wakeAt = nextFrameAt;
            }
            if (slideshow && nextSlideAt < wakeAt) wakeAt = nextSlideAt;

            bool showOverlay = now < ovl;
            if (showOverlay != overlayShown) { overlayShown = showOverlay; changed = true; }
            if (showOverlay && ovl < wakeAt) wakeAt = ovl;

            if (!changed) return null;

            using (var g = Graphics.FromImage(canvas))
            {
                g.DrawImage(item.Frame(frame), new Rectangle(0, 0, Renderer.W, Renderer.H));
                if (showOverlay)
                {
                    string tag = "S" + cfg.Button;
                    if (!string.IsNullOrWhiteSpace(cfg.Name)) tag += " · " + cfg.DisplayName();
                    DrawOverlay(g, tag + "   " + (idx + 1) + "/" + n);
                }
            }
            return canvas;
        }

        void DrawOverlay(Graphics g, string text)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var size = g.MeasureString(text, overlayFont, PointF.Empty, StringFormat.GenericTypographic);
            int w = Math.Min(Renderer.W - 12, (int)size.Width + 16);
            using (var bg = new SolidBrush(Color.FromArgb(185, 0, 0, 0))) g.FillRectangle(bg, 6, 6, w, 24);
            using (var fg = new SolidBrush(Color.White))
                g.DrawString(text, overlayFont, fg, new RectangleF(14, 10, w - 12, 18), StringFormat.GenericTypographic);
        }

        public void Dispose()
        {
            Release();
            canvas.Dispose();
            overlayFont.Dispose();
        }
    }
}

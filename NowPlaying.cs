// FIP Monitor - "tocando agora" (S6) pelo controle de mídia do Windows.
// Funciona com o Spotify e com qualquer player que apareça no painel de mídia do Windows.
// As operações assíncronas do WinRT são esperadas verificando o status (roda numa thread própria),
// o que evita depender do SDK do Windows para compilar.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace FipMonitor
{
    sealed class NowPlaying : IDisposable
    {
        public sealed class Info
        {
            public string App = "", Title = "", Artist = "", Album = "";
            public bool Playing, HasArt;
        }

        const int CoverSize = Renderer.H; // capa quadrada com a altura toda da tela (240)

        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Thread thread;
        volatile bool running = true;

        GlobalSystemMediaTransportControlsSessionManager manager;
        GlobalSystemMediaTransportControlsSession session; // usado pelos comandos
        Info info;      // null = nada tocando
        Bitmap frame;   // quadro 320x240 pronto
        long version;
        string key;
        int artTries;
        string lastError;

        public event EventHandler Changed;

        public NowPlaying()
        {
            frame = Compose(null);
            thread = new Thread(Run) { IsBackground = true, Name = "Tocando agora" };
            thread.Start();
        }

        public Info Current { get { lock (gate) return info; } }
        public bool HasSession { get { lock (gate) return info != null; } }

        // Desenha o quadro atual em dst se ele mudou desde 'seen' (ou se force).
        public bool DrawInto(Bitmap dst, ref long seen, bool force)
        {
            lock (gate)
            {
                if (!force && seen == version) return false;
                seen = version;
                using (var g = Graphics.FromImage(dst))
                    g.DrawImage(frame, new Rectangle(0, 0, Renderer.W, Renderer.H));
                return true;
            }
        }

        // --------------------------------------------------------- comandos
        public void TogglePlayPause() { Command("tocar/pausar", s => s.TryTogglePlayPauseAsync()); }
        public void Next() { Command("próxima", s => s.TrySkipNextAsync()); }
        public void Previous() { Command("anterior", s => s.TrySkipPreviousAsync()); }

        void Command(string name, Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> f)
        {
            GlobalSystemMediaTransportControlsSession s;
            lock (gate) s = session;
            if (s == null) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Log.W("mídia: {0} -> {1}", name, Wait(f(s))); }
                catch (Exception ex) { Log.W("mídia: {0} falhou: {1}", name, ex.Message); }
                Thread.Sleep(150);
                wake.Set(); // atualiza logo em seguida
            });
        }

        // ------------------------------------------------------- consulta
        void Run()
        {
            while (running)
            {
                try
                {
                    Poll();
                    lastError = null;
                }
                catch (Exception ex)
                {
                    if (lastError != ex.Message) Log.W("tocando agora: " + ex.Message);
                    lastError = ex.Message;
                }
                wake.WaitOne(1000);
            }
        }

        void Poll()
        {
            if (manager == null)
                manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());

            var s = Pick();
            if (s == null)
            {
                Publish(null, null, key != null ? Compose(null) : null);
                key = null;
                return;
            }

            var props = Wait(s.TryGetMediaPropertiesAsync());
            var pb = s.GetPlaybackInfo();
            var inf = new Info
            {
                App = PrettyApp(s.SourceAppUserModelId),
                Title = props.Title ?? "",
                Artist = props.Artist ?? "",
                Album = props.AlbumTitle ?? "",
                Playing = pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
            };

            string k = inf.App + "|" + inf.Title + "|" + inf.Artist + "|" + inf.Album;
            bool trackChanged = k != key;
            if (trackChanged)
            {
                key = k;
                artTries = 0;
            }

            bool hadArt;
            lock (gate) hadArt = !trackChanged && info != null && info.HasArt;
            inf.HasArt = hadArt;

            Bitmap newFrame = null;
            // o player às vezes publica a capa um pouco depois do título: tenta algumas vezes
            if (!hadArt && artTries < 5 && props.Thumbnail != null)
            {
                artTries++;
                using (var cover = LoadThumb(props.Thumbnail))
                    if (cover != null)
                    {
                        newFrame = Compose(cover);
                        inf.HasArt = true;
                        Log.W("capa carregada: {0} – {1} ({2}x{3})", inf.Artist, inf.Title, cover.Width, cover.Height);
                    }
            }
            if (newFrame == null && trackChanged) newFrame = Compose(null);
            Publish(s, inf, newFrame);
        }

        GlobalSystemMediaTransportControlsSession Pick()
        {
            // prefere uma sessão que esteja tocando; senão, a sessão "atual" do Windows
            foreach (var x in manager.GetSessions())
            {
                var pb = x.GetPlaybackInfo();
                if (pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    return x;
            }
            return manager.GetCurrentSession();
        }

        void Publish(GlobalSystemMediaTransportControlsSession s, Info inf, Bitmap newFrame)
        {
            bool changed;
            lock (gate)
            {
                session = s;
                changed = !Same(info, inf);
                info = inf;
                if (newFrame != null)
                {
                    frame.Dispose();
                    frame = newFrame;
                    version++;
                    changed = true;
                }
            }
            if (changed)
            {
                var h = Changed;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        static bool Same(Info a, Info b)
        {
            if (a == null || b == null) return a == b;
            return a.App == b.App && a.Title == b.Title && a.Artist == b.Artist && a.Album == b.Album &&
                   a.Playing == b.Playing && a.HasArt == b.HasArt;
        }

        static string PrettyApp(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string s = id;
            int bang = s.LastIndexOf('!');
            if (bang >= 0) s = s.Substring(bang + 1);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && dot < s.Length - 1) s = s.Substring(dot + 1);
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
        }

        static Bitmap LoadThumb(IRandomAccessStreamReference r)
        {
            using (var ras = Wait(r.OpenReadAsync()))
            {
                if (ras.Size == 0) return null;
                using (var reader = new DataReader(ras))
                {
                    uint n = Wait(reader.LoadAsync((uint)ras.Size));
                    var bytes = new byte[n];
                    reader.ReadBytes(bytes);
                    using (var ms = new MemoryStream(bytes))
                    using (var img = Image.FromStream(ms))
                        return new Bitmap(img);
                }
            }
        }

        static T Wait<T>(IAsyncOperation<T> op)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (op.Status == AsyncStatus.Started)
            {
                if (sw.ElapsedMilliseconds > 5000)
                {
                    op.Cancel();
                    throw new TimeoutException("o Windows não respondeu a tempo");
                }
                Thread.Sleep(5);
            }
            if (op.Status != AsyncStatus.Completed)
                throw new InvalidOperationException("operação de mídia terminou com " + op.Status, op.ErrorCode);
            return op.GetResults();
        }

        // ------------------------------------------------------------ desenho
        // Capa quadrada no centro; as laterais mostram a própria capa bem desfocada,
        // tingida com a cor predominante. Sem capa: fundo escuro com uma nota musical.
        public static Bitmap Compose(Bitmap cover)
        {
            var b = new Bitmap(Renderer.W, Renderer.H, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b))
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;

                if (cover == null)
                {
                    g.Clear(Color.FromArgb(18, 20, 24));
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    using (var f = new Font("Segoe UI Symbol", 96f, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var br = new SolidBrush(Color.FromArgb(58, 64, 74)))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("♪", f, br, new RectangleF(0, 0, Renderer.W, Renderer.H), sf);
                    return b;
                }

                Rectangle square = CenterCrop(cover.Width, cover.Height, 1, 1);
                Rectangle wide = CenterCrop(cover.Width, cover.Height, 4, 3);
                Color dom = Dominant(cover, square);

                // desfoque: reduz muito e amplia de volta, em duas etapas para ficar suave
                using (var tiny = new Bitmap(8, 6, PixelFormat.Format24bppRgb))
                using (var mid = new Bitmap(40, 30, PixelFormat.Format24bppRgb))
                {
                    using (var tg = Graphics.FromImage(tiny))
                    {
                        tg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        tg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        tg.DrawImage(cover, new Rectangle(0, 0, 8, 6), wide.X, wide.Y, wide.Width, wide.Height, GraphicsUnit.Pixel, ia);
                    }
                    using (var mg = Graphics.FromImage(mid))
                    {
                        mg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        mg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        mg.DrawImage(tiny, new Rectangle(0, 0, 40, 30), 0, 0, 8, 6, GraphicsUnit.Pixel, ia);
                    }
                    g.DrawImage(mid, new Rectangle(0, 0, Renderer.W, Renderer.H), 0, 0, 40, 30, GraphicsUnit.Pixel, ia);
                }

                // tinge com a cor predominante e escurece um pouco, para a capa se destacar
                using (var tint = new SolidBrush(Color.FromArgb(140, dom))) g.FillRectangle(tint, 0, 0, Renderer.W, Renderer.H);
                using (var dark = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) g.FillRectangle(dark, 0, 0, Renderer.W, Renderer.H);

                int x = (Renderer.W - CoverSize) / 2;
                g.DrawImage(cover, new Rectangle(x, 0, CoverSize, CoverSize),
                            square.X, square.Y, square.Width, square.Height, GraphicsUnit.Pixel, ia);
            }
            return b;
        }

        static Rectangle CenterCrop(int w, int h, int rw, int rh)
        {
            // maior retângulo com proporção rw:rh centralizado na imagem
            if ((long)w * rh > (long)h * rw)
            {
                int cw = (int)((long)h * rw / rh);
                return new Rectangle((w - cw) / 2, 0, cw, h);
            }
            int ch = (int)((long)w * rh / rw);
            return new Rectangle(0, (h - ch) / 2, w, ch);
        }

        // Cor predominante: histograma de cores reduzidas, dando mais peso às cores saturadas
        // e ignorando quase-preto e quase-branco (a não ser que a capa seja só isso).
        static Color Dominant(Bitmap cover, Rectangle src)
        {
            const int N = 32;
            using (var small = new Bitmap(N, N, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(cover, new Rectangle(0, 0, N, N), src.X, src.Y, src.Width, src.Height, GraphicsUnit.Pixel);
                }

                var weight = new Dictionary<int, double>();
                var sum = new Dictionary<int, double[]>();
                double ar = 0, ag = 0, ab = 0;
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        Color c = small.GetPixel(x, y);
                        ar += c.R; ag += c.G; ab += c.B;
                        float bright = c.GetBrightness(), sat = c.GetSaturation();
                        if (bright < 0.08f || bright > 0.95f) continue;
                        int k = (c.R >> 4) << 8 | (c.G >> 4) << 4 | (c.B >> 4);
                        double w = 1 + 3 * sat;
                        double cur;
                        weight.TryGetValue(k, out cur);
                        weight[k] = cur + w;
                        double[] acc;
                        if (!sum.TryGetValue(k, out acc)) sum[k] = acc = new double[4];
                        acc[0] += c.R * w; acc[1] += c.G * w; acc[2] += c.B * w; acc[3] += w;
                    }

                if (weight.Count == 0)
                    return Color.FromArgb((int)(ar / (N * N)), (int)(ag / (N * N)), (int)(ab / (N * N)));

                int best = -1;
                double bestW = -1;
                foreach (var kv in weight)
                    if (kv.Value > bestW) { bestW = kv.Value; best = kv.Key; }
                var a = sum[best];
                return Color.FromArgb((int)(a[0] / a[3]), (int)(a[1] / a[3]), (int)(a[2] / a[3]));
            }
        }

        public void Dispose()
        {
            running = false;
            wake.Set();
            thread.Join(2000);
            lock (gate) frame.Dispose();
        }
    }
}

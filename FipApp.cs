// FIP Monitor - conexão com o painel, botões, knobs e loop de desenho.
//
// Telas (índice da "view"):
//   0 = Geral (S1), 1 = CPU (S2), 2 = GPU (S3), 3..4 = galerias de S4..S5, 5 = tocando agora (S6).
// Botões S1..S3 escolhem a tela; S4..S5 abrem a galeria (apertar de novo passa para a próxima imagem);
// S6 abre o "tocando agora" (apertar de novo toca/pausa).
// Knob esquerdo troca de tela; knob direito troca de imagem na galeria ou de faixa no S6
// (nas telas de métricas, troca de tela).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Text;
using System.Threading;

namespace FipMonitor
{
    sealed class FipApp
    {
        public const int ViewCount = 6;
        public const int MusicView = 5;
        const uint Page = 1;

        static bool IsGallery(int v) { return v >= 3 && v < MusicView; }

        sealed class Dev
        {
            public IntPtr Handle;
            public bool Active;
            public uint Buttons;
            public string Serial;
            public bool LedsDirty = true;
            public bool LoggedImageError;
        }

        readonly object gate = new object();
        readonly List<Dev> devs = new List<Dev>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly History history = new History();
        readonly Renderer renderer = new Renderer();
        readonly MediaPlayer media = new MediaPlayer();
        readonly NowPlaying nowPlaying = new NowPlaying();
        readonly Bitmap musicCanvas = new Bitmap(Renderer.W, Renderer.H, PixelFormat.Format24bppRgb);
        long musicSeen = -1; // só na thread de desenho

        readonly object previewLock = new object();
        readonly Bitmap preview = new Bitmap(Renderer.W, Renderer.H, PixelFormat.Format24bppRgb);
        long frameId;
        volatile bool previewEnabled;
        volatile bool afterburnerOk;
        int forceRedraw = 1;

        // os delegates ficam em campos para não serem coletados enquanto a DLL os usa
        DirectOutput.EnumerateCallback enumCb;
        DirectOutput.DeviceChangeCallback deviceCb;
        DirectOutput.PageChangeCallback pageCb;
        DirectOutput.SoftButtonCallback buttonCb;

        Thread worker;
        volatile bool running;
        bool initialized;
        int view;
        AppConfig config = new AppConfig(); // cópia própria; trocada inteira em ApplyConfig

        public event EventHandler StateChanged;

        public int CurrentView { get { lock (gate) return view; } }
        public int DeviceCount { get { lock (gate) return devs.Count; } }
        public bool AnyPageActive { get { lock (gate) return devs.Any(d => d.Active); } }
        public bool AfterburnerOk { get { return afterburnerOk; } }
        public NowPlaying Music { get { return nowPlaying; } }

        public bool PreviewEnabled
        {
            get { return previewEnabled; }
            set { previewEnabled = value; if (value) Redraw(); }
        }

        public void Start()
        {
            DirectOutput.Load();
            Log.W("DirectOutput carregada de {0}", DirectOutput.LoadedFrom);

            int hr = DirectOutput.DirectOutput_Initialize("FIP Monitor");
            if (hr != 0) throw new InvalidOperationException("DirectOutput_Initialize falhou (" + Log.Hr(hr) + ").");
            initialized = true;

            enumCb = OnEnumerate;
            deviceCb = OnDeviceChange;
            pageCb = OnPageChange;
            buttonCb = OnButtons;

            hr = DirectOutput.DirectOutput_RegisterDeviceCallback(deviceCb, IntPtr.Zero);
            if (hr != 0) Log.W("RegisterDeviceCallback {0}", Log.Hr(hr));
            hr = DirectOutput.DirectOutput_Enumerate(enumCb, IntPtr.Zero);
            if (hr != 0) Log.W("Enumerate {0}", Log.Hr(hr));

            nowPlaying.Changed += (s, e) => { wake.Set(); Raise(); };

            running = true;
            worker = new Thread(Loop) { IsBackground = true, Name = "FIP render" };
            worker.Start();
        }

        // ----------------------------------------------- comandos (qualquer thread)
        public void ApplyConfig(AppConfig c)
        {
            lock (gate) config = c;
            media.Invalidate();
            Redraw();
            Raise();
        }

        public void SetView(int v)
        {
            if (v < 0 || v >= ViewCount) return;
            lock (gate)
            {
                view = v;
                foreach (var d in devs) d.LedsDirty = true;
            }
            if (IsGallery(v)) media.ShowOverlay();
            Redraw();
            Raise();
        }

        // n = 1..6, igual aos botões S1..S6 do painel
        public void PressButton(int n)
        {
            if (n >= 1 && n <= 3) { SetView(n - 1); return; }
            if (n < 4 || n > 6) return;
            int v = n - 1;
            if (v == MusicView)
            {
                if (CurrentView == MusicView) nowPlaying.TogglePlayPause();
                else SetView(MusicView);
                return;
            }
            if (CurrentView == v && SlotCount(v - 3) > 1) StepItem(v - 3, +1);
            else SetView(v);
        }

        // Mostra uma imagem específica da galeria (usado pela janela).
        public void ShowSlotItem(int button, int index)
        {
            media.SetIndex(button - AppConfig.FirstSlotButton, Math.Max(0, index));
            SetView(button - 1);
        }

        public void StepView(int delta)
        {
            int v = CurrentView;
            for (int i = 0; i < ViewCount; i++)
            {
                v = ((v + delta) % ViewCount + ViewCount) % ViewCount;
                if (v < 3) break;
                if (IsGallery(v) && SlotCount(v - 3) > 0) break;
                if (v == MusicView && nowPlaying.HasSession) break;
            }
            SetView(v);
        }

        void StepItemOrView(int delta)
        {
            int v = CurrentView;
            if (v == MusicView)
            {
                if (delta > 0) nowPlaying.Next();
                else nowPlaying.Previous();
            }
            else if (IsGallery(v) && SlotCount(v - 3) > 1) StepItem(v - 3, delta);
            else StepView(delta);
        }

        void StepItem(int slot, int delta)
        {
            media.Step(slot, delta);
            Redraw();
        }

        int SlotCount(int slot)
        {
            AppConfig c;
            lock (gate) c = config;
            var s = c.Find(slot + AppConfig.FirstSlotButton);
            return s == null ? 0 : s.Files.Count;
        }

        void Redraw()
        {
            Interlocked.Exchange(ref forceRedraw, 1);
            wake.Set();
        }

        // Cópia do último quadro desenhado, ou null se não mudou desde 'seen'.
        public Bitmap TakePreview(ref long seen)
        {
            lock (previewLock)
            {
                if (frameId == seen) return null;
                seen = frameId;
                return (Bitmap)preview.Clone();
            }
        }

        // ---------------------------------------------------- callbacks do SDK
        void OnEnumerate(IntPtr h, IntPtr ctx) { AddDevice(h); }

        void OnDeviceChange(IntPtr h, bool added, IntPtr ctx)
        {
            if (added) { AddDevice(h); return; }
            lock (gate) devs.RemoveAll(d => d.Handle == h);
            Log.W("FIP desconectado");
            Raise();
        }

        void AddDevice(IntPtr h)
        {
            Guid type;
            int hr = DirectOutput.DirectOutput_GetDeviceType(h, out type);
            if (hr != 0 || type != DirectOutput.DeviceTypeFip)
            {
                Log.W("dispositivo ignorado (tipo {0}, {1})", type, Log.Hr(hr));
                return;
            }

            var dev = new Dev { Handle = h };
            var sb = new StringBuilder(64);
            if (DirectOutput.DirectOutput_GetSerialNumber(h, sb, (uint)sb.Capacity) == 0) dev.Serial = sb.ToString();

            lock (gate)
            {
                if (devs.Any(d => d.Handle == h)) return;
                devs.Add(dev);
            }

            DirectOutput.DirectOutput_RegisterPageCallback(h, pageCb, IntPtr.Zero);
            DirectOutput.DirectOutput_RegisterSoftButtonCallback(h, buttonCb, IntPtr.Zero);
            hr = DirectOutput.DirectOutput_AddPage(h, Page, "FIP Monitor", DirectOutput.FLAG_SET_AS_ACTIVE);
            lock (gate) dev.Active = hr == 0;
            Log.W("FIP {0} conectado, AddPage {1}", dev.Serial ?? "?", Log.Hr(hr));
            Redraw();
            Raise();
        }

        void OnPageChange(IntPtr h, uint page, bool active, IntPtr ctx)
        {
            Log.W("página {0} {1}", page, active ? "ativa" : "inativa");
            if (page != Page) return;
            lock (gate)
            {
                var d = devs.FirstOrDefault(x => x.Handle == h);
                if (d != null) { d.Active = active; if (active) d.LedsDirty = true; }
            }
            if (active) Redraw();
            Raise();
        }

        void OnButtons(IntPtr h, uint buttons, IntPtr ctx)
        {
            uint pressed;
            lock (gate)
            {
                var d = devs.FirstOrDefault(x => x.Handle == h);
                if (d == null) return;
                pressed = buttons & ~d.Buttons;
                d.Buttons = buttons;
            }
            Log.W("botões 0x{0:X3} (novos 0x{1:X3})", buttons, pressed);

            // botões: só na borda de subida
            uint[] bits = { DirectOutput.Btn1, DirectOutput.Btn2, DirectOutput.Btn3,
                            DirectOutput.Btn4, DirectOutput.Btn5, DirectOutput.Btn6 };
            for (int i = 0; i < bits.Length; i++)
                if ((pressed & bits[i]) != 0) { PressButton(i + 1); break; }

            // knobs: cada evento com o bit ligado conta como um passo
            if ((buttons & DirectOutput.BtnRight) != 0) StepView(+1);
            else if ((buttons & DirectOutput.BtnLeft) != 0) StepView(-1);
            if ((buttons & DirectOutput.BtnUp) != 0) StepItemOrView(+1);
            else if ((buttons & DirectOutput.BtnDown) != 0) StepItemOrView(-1);
        }

        // --------------------------------------------------------- desenho
        void Loop()
        {
            DateTime nextSample = DateTime.MinValue;
            Snapshot snap = null;
            while (running)
            {
                DateTime wakeAt = DateTime.UtcNow.AddSeconds(1);
                try
                {
                    bool force = Interlocked.Exchange(ref forceRedraw, 0) != 0;
                    DateTime now = DateTime.UtcNow;
                    if (now >= nextSample)
                    {
                        snap = Sensors.Sample();
                        afterburnerOk = snap.AfterburnerOk;
                        history.Add(snap);
                        nextSample = now.AddSeconds(1);
                        force = true; // métricas e relógio mudaram
                    }
                    wakeAt = nextSample;

                    int v;
                    AppConfig cfg;
                    lock (gate) { v = view; cfg = config; }

                    Bitmap frame;
                    if (v < 3)
                    {
                        media.Release();
                        frame = force ? renderer.Draw((View)v, snap, history) : null;
                    }
                    else if (v == MusicView)
                    {
                        media.Release();
                        frame = nowPlaying.DrawInto(musicCanvas, ref musicSeen, force) ? musicCanvas : null;
                    }
                    else
                    {
                        DateTime mediaWake;
                        frame = media.Tick(v - 3, cfg.Find(v + 1), now, force, renderer, out mediaWake);
                        if (mediaWake < wakeAt) wakeAt = mediaWake;
                    }
                    if (frame != null) Push(frame, v);
                }
                catch (Exception ex) { Log.W("erro no loop: " + ex); }

                double ms = (wakeAt - DateTime.UtcNow).TotalMilliseconds;
                wake.WaitOne((int)Math.Max(1, Math.Min(1000, ms)));
            }
        }

        void Push(Bitmap frame, int v)
        {
            if (previewEnabled)
                lock (previewLock)
                {
                    using (var g = Graphics.FromImage(preview))
                        g.DrawImage(frame, new Rectangle(0, 0, Renderer.W, Renderer.H));
                    frameId++;
                }

            Dev[] targets;
            lock (gate) targets = devs.Where(d => d.Active).ToArray();
            if (targets.Length == 0) return;

            byte[] buf = Renderer.ToFipBuffer(frame);
            foreach (var d in targets)
            {
                int hr = DirectOutput.DirectOutput_SetImage(d.Handle, Page, 0, (uint)buf.Length, buf);
                if (hr == DirectOutput.E_PAGENOTACTIVE)
                {
                    lock (gate) d.Active = false;
                    continue;
                }
                if (hr != 0 && !d.LoggedImageError)
                {
                    d.LoggedImageError = true;
                    Log.W("SetImage falhou {0}", Log.Hr(hr));
                }

                bool leds;
                lock (gate) { leds = d.LedsDirty; d.LedsDirty = false; }
                if (leds) SetLeds(d, (uint)v + 1);
            }
        }

        // LED aceso no botão da tela atual (S1..S6); 0 apaga todos
        static void SetLeds(Dev d, uint lit)
        {
            for (uint i = 1; i <= 6; i++)
            {
                int hr = DirectOutput.DirectOutput_SetLed(d.Handle, Page, i, i == lit ? 1u : 0u);
                if (hr != 0) Log.W("SetLed({0}) {1}", i, Log.Hr(hr));
            }
        }

        // Apaga os LEDs, remove a página do FIP Monitor e libera o SDK.
        public void Shutdown()
        {
            if (!initialized) return;
            running = false;
            wake.Set();
            if (worker != null && !worker.Join(3000)) Log.W("a thread de desenho não terminou a tempo");

            Dev[] all;
            lock (gate) { all = devs.ToArray(); devs.Clear(); }
            foreach (var d in all)
            {
                if (d.Active) SetLeds(d, 0);
                Log.W("RemovePage {0}", Log.Hr(DirectOutput.DirectOutput_RemovePage(d.Handle, Page)));
            }
            Log.W("Deinitialize {0}", Log.Hr(DirectOutput.DirectOutput_Deinitialize()));
            initialized = false;
            media.Dispose();
            nowPlaying.Dispose();
            musicCanvas.Dispose();
            renderer.Dispose();
            Raise();
        }

        void Raise()
        {
            var h = StateChanged;
            if (h != null) h(this, EventArgs.Empty);
        }
    }
}

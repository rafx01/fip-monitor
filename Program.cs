// FIP Monitor - ponto de entrada e opções de linha de comando.

using System;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FipMonitor
{
    static class Program
    {
        public const string MutexName = @"Local\FipMonitor.Instance";
        public const string RestoreEventName = @"Local\FipMonitor.Restore";
        public const string ShowEventName = @"Local\FipMonitor.Show";
        public static EventWaitHandle ShowSignal;
        const string Title = "FIP Monitor";

        [STAThread]
        static int Main(string[] args)
        {
            Log.Init();
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Fatal(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Fatal(e.ExceptionObject as Exception);

            var a = args.Select(x => x.ToLowerInvariant()).ToArray();
            if (a.Length > 0 && a[0] == "--preview") return Preview(args.Length > 1 ? args[1] : ".");
            if (a.Contains("--restaurar")) return RestoreCli(a.Contains("--sem-confirmar"));
            bool startHidden = a.Contains("--minimizado");

            bool created;
            using (var mutex = new Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    // já está rodando: pede para a outra instância abrir a janela
                    EventWaitHandle ev;
                    if (EventWaitHandle.TryOpenExisting(ShowEventName, out ev)) using (ev) ev.Set();
                    return 1;
                }
                try
                {
                    Log.W("---- FIP Monitor iniciado" + (startHidden ? " (minimizado)" : ""));
                    try { Startup.RefreshPath(); }
                    catch (Exception ex) { Log.W("não foi possível conferir a inicialização: " + ex.Message); }

                    var config = AppConfig.Load();
                    var app = new FipApp();
                    app.ApplyConfig(config.Clone());
                    app.SetView(config.LastView);

                    // Ao entrar no Windows o serviço do FIP pode ainda estar subindo: tenta por até 1 minuto.
                    int attempts = startHidden ? 12 : 1;
                    for (int i = 1; ; i++)
                    {
                        try { app.Start(); break; }
                        catch (Exception ex)
                        {
                            Log.W("falha ao iniciar (tentativa {0}/{1}): {2}", i, attempts, ex.Message);
                            if (i < attempts) { Thread.Sleep(5000); continue; }
                            app.Shutdown();
                            MessageBox.Show("Não foi possível iniciar o FIP Monitor:\n\n" + ex.Message, Title,
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return 2;
                        }
                    }
                    Application.Run(new TrayContext(app, config, !startHidden));
                    Log.W("---- FIP Monitor encerrado");
                    return 0;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        // FipMonitor.exe --restaurar [--sem-confirmar]
        static int RestoreCli(bool noConfirm)
        {
            if (!noConfirm && MessageBox.Show(
                    "Restaurar o FIP ao padrão?\n\nSe o FIP Monitor estiver aberto, ele será fechado. Depois o serviço " +
                    "Logitech DirectOutput será reiniciado (o Windows vai pedir permissão de administrador).",
                    "Restaurar painel", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return 1;

            EventWaitHandle ev;
            if (EventWaitHandle.TryOpenExisting(RestoreEventName, out ev))
            {
                using (ev) ev.Set();
                using (var m = new Mutex(false, MutexName))
                {
                    bool got;
                    try { got = m.WaitOne(15000); }
                    catch (AbandonedMutexException) { got = true; }
                    if (got) m.ReleaseMutex();
                }
            }

            string err = PanelService.RestartElevated();
            MessageBox.Show(err == null
                    ? "Painel restaurado: o serviço DirectOutput foi reiniciado e o FIP voltou à tela padrão."
                    : "Não foi possível reiniciar o serviço DirectOutput (" + err + ").",
                "Restaurar painel", MessageBoxButtons.OK,
                err == null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return err == null ? 0 : 3;
        }

        // FipMonitor.exe --preview <pasta> [arquivo-de-imagem]: grava as telas em PNG sem tocar no FIP
        static int Preview(string dir)
        {
            Directory.CreateDirectory(dir);
            var h = new History();
            Snapshot s = null;
            for (int i = 0; i < 3; i++)
            {
                s = Sensors.Sample();
                h.Add(s);
                if (i < 2) Thread.Sleep(1000);
            }
            using (var r = new Renderer())
            {
                foreach (View v in Enum.GetValues(typeof(View)))
                {
                    var bmp = r.Draw(v, s, h);
                    if (Renderer.ToFipBuffer(bmp).Length != Renderer.W * Renderer.H * 3)
                        throw new InvalidOperationException("tamanho de buffer inesperado");
                    bmp.Save(Path.Combine(dir, "preview-" + v.ToString().ToLowerInvariant() + ".png"), ImageFormat.Png);
                }
                r.DrawEmptySlot(4).Save(Path.Combine(dir, "preview-s4-vazio.png"), ImageFormat.Png);
            }

            // S6: espera até 4 s pela capa do que estiver tocando
            using (var np = new NowPlaying())
            using (var bmp = new System.Drawing.Bitmap(Renderer.W, Renderer.H, PixelFormat.Format24bppRgb))
            {
                for (int i = 0; i < 40; i++)
                {
                    var info = np.Current;
                    if (info != null && info.HasArt) break;
                    Thread.Sleep(100);
                }
                long seen = -1;
                np.DrawInto(bmp, ref seen, true);
                bmp.Save(Path.Combine(dir, "preview-s6.png"), ImageFormat.Png);
                NowPlaying.Compose(null).Save(Path.Combine(dir, "preview-s6-vazio.png"), ImageFormat.Png);
            }
            return 0;
        }

        static void Fatal(Exception ex)
        {
            Log.W("erro não tratado: " + ex);
            try
            {
                MessageBox.Show("Erro inesperado no FIP Monitor:\n\n" + (ex != null ? ex.Message : "?") +
                    "\n\nDetalhes em " + Log.FilePath, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
    }
}

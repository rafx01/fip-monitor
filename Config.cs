// FIP Monitor - configuração salva em Documentos\FIP Monitor\config.xml

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace FipMonitor
{
    // Uma galeria de fotos/GIFs presa a um botão (S4 ou S5; o S6 é o "tocando agora").
    public class SlotConfig
    {
        public int Button;
        public string Name = "";
        public List<string> Files = new List<string>();
        public bool Fill = true;      // true = preenche a tela cortando; false = mostra inteira com bordas
        public int SlideSeconds;      // 0 = só troca pelo botão ou knob

        public string DisplayName()
        {
            return string.IsNullOrWhiteSpace(Name) ? "S" + Button : Name.Trim();
        }

        public SlotConfig Clone()
        {
            return new SlotConfig
            {
                Button = Button, Name = Name, Files = new List<string>(Files),
                Fill = Fill, SlideSeconds = SlideSeconds
            };
        }
    }

    public class AppConfig
    {
        public const int FirstSlotButton = 4, LastSlotButton = 5;

        public int LastView;
        public List<SlotConfig> Slots = new List<SlotConfig>();

        static string FilePath { get { return Path.Combine(Log.Dir, "config.xml"); } }

        // Galeria do botão (4..6); cria se ainda não existir. Use só na cópia da interface.
        public SlotConfig Slot(int button)
        {
            var s = Find(button);
            if (s == null)
            {
                s = new SlotConfig { Button = button };
                Slots.Add(s);
            }
            return s;
        }

        // Só leitura: não altera a lista (seguro para a cópia usada pela thread do painel).
        public SlotConfig Find(int button)
        {
            return Slots.FirstOrDefault(x => x.Button == button);
        }

        public AppConfig Clone()
        {
            return new AppConfig { LastView = LastView, Slots = Slots.Select(s => s.Clone()).ToList() };
        }

        public static AppConfig Load()
        {
            AppConfig c = null;
            try
            {
                // migra a config do local antigo (AppData) na primeira vez
                string old = Path.Combine(Log.OldDir, "config.xml");
                if (!File.Exists(FilePath) && File.Exists(old))
                {
                    Directory.CreateDirectory(Log.Dir);
                    File.Copy(old, FilePath);
                    Log.W("config migrada de {0}", old);
                }

                if (File.Exists(FilePath))
                    using (var f = File.OpenRead(FilePath))
                        c = (AppConfig)new XmlSerializer(typeof(AppConfig)).Deserialize(f);
            }
            catch (Exception ex) { Log.W("config.xml inválido, usando o padrão: " + ex.Message); }
            if (c == null) c = new AppConfig();
            for (int b = FirstSlotButton; b <= LastSlotButton; b++) c.Slot(b);
            c.Slots = c.Slots.Where(s => s.Button >= FirstSlotButton && s.Button <= LastSlotButton)
                             .GroupBy(s => s.Button).Select(g => g.First()).OrderBy(s => s.Button).ToList();
            if (c.LastView < 0 || c.LastView > 5) c.LastView = 0;
            return c;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Log.Dir);
                string tmp = FilePath + ".tmp";
                using (var f = File.Create(tmp))
                    new XmlSerializer(typeof(AppConfig)).Serialize(f, this);
                // a versão anterior fica em config.bak, para poder desfazer uma perda
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath.Replace(".xml", ".bak"));
                else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.W("não foi possível salvar a configuração: " + ex.Message); }
        }
    }
}

using System;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using TubeKit;

namespace MagAssist
{
    internal static class Settings
    {
        static readonly string[] Reaches = { "Off", "5 cm", "10 cm", "15 cm", "20 cm", "25 cm", "30 cm", "35 cm", "40 cm" };
        static readonly string[] Angles = { "40 degrees", "60 degrees", "90 degrees", "Any" };

        internal static ConfigEntry<string> ReachChoice, AngleChoice;
        internal static SettingsPage Page;

        /// <summary>Metres from the start of the insertion. 0 is off.</summary>
        internal static float Reach { get; private set; }

        /// <summary>Degrees the magazine may be off the angle it goes in at.</summary>
        internal static float Angle { get; private set; }

        internal static void Bind(ConfigFile config)
        {
            ReachChoice = config.Bind("General", "Reach", "10 cm", new ConfigDescription(
                "How far from the mag well a magazine is taken, when it is in one hand and the gun's main grip is in the other.",
                new AcceptableValueList<string>(Reaches)));
            AngleChoice = config.Bind("General", "Angle", "60 degrees", new ConfigDescription(
                "How far the magazine may be tilted from the angle it goes in at.", new AcceptableValueList<string>(Angles)));
            var looked = config.Bind("General", "ImportChecked", false,
                "Set once the mod has looked for the settings of the headset version of the Gun Rig mod.");
            if (!looked.Value)
            {
                try { ImportFromSave(); }
                catch (Exception e) { Plugin.Mod.Log.Warning("No settings were taken from the save: " + e.Message); }
                looked.Value = true;
            }
            ReachChoice.SettingChanged += (s, e) => Read();
            AngleChoice.SettingChanged += (s, e) => Read();
            Read();
        }

        // The headset version of the Gun Rig mod had this feature and kept its settings in the game's save, which RETUBED
        // brings over. It is read once, on the first start, and never written.
        static void ImportFromSave()
        {
            string saves = Path.Combine(Footlong.PortCompat.RecompPaths.PersistentDataPath, "SaveData");
            if (!Directory.Exists(saves)) return;
            string[] profiles = Directory.GetDirectories(saves, "Profile*");
            Array.Sort(profiles, StringComparer.Ordinal);
            foreach (string profile in profiles)
            {
                string path = Path.Combine(profile, "footlong.base", "Settings.json.gz");
                if (!File.Exists(path)) continue;
                string text;
                using (var file = File.OpenRead(path))
                using (var zip = new GZipStream(file, CompressionMode.Decompress))
                using (var reader = new StreamReader(zip))
                    text = reader.ReadToEnd();
                var reach = Regex.Match(text, "\"gunrig\\.magReach\"\\s*:\\s*([0-9]+)");
                var angle = Regex.Match(text, "\"gunrig\\.magAngle\"\\s*:\\s*([0-9]+)");
                if (!reach.Success || !angle.Success) continue;
                // Off there means it was never switched on. Installing this mod is switching it on.
                int r = int.Parse(reach.Groups[1].Value), a = int.Parse(angle.Groups[1].Value);
                if (r > 0 && r < Reaches.Length) ReachChoice.Value = Reaches[r];
                if (a < Angles.Length) AngleChoice.Value = Angles[a];
                Plugin.Mod.Log.Info("Your mag well reach settings from the headset version were taken over.");
                return;
            }
        }

        static void Read()
        {
            Reach = Math.Max(0, Array.IndexOf(Reaches, ReachChoice.Value)) * 0.05f;
            switch (AngleChoice.Value)
            {
                case "40 degrees": Angle = 40f; break;
                case "90 degrees": Angle = 90f; break;
                case "Any": Angle = 180f; break;
                default: Angle = 60f; break;
            }
        }

        internal static void AddPage(TubeMod mod)
        {
            Page = mod.Settings.AddPage("Mag Assist", new SettingsPageOptions { OnConfiguR = true });
            Page.Choice(ReachChoice, "Mag well reach").EnabledWhen = () => Plugin.Patch.IsAvailable;
            Page.Choice(AngleChoice, "Angle").EnabledWhen = () => Plugin.Patch.IsAvailable;
            if (!Plugin.Patch.IsAvailable) Page.Label("Not available on this game build.");
        }
    }
}

using System;
using System.IO;
using System.Text.Json;
namespace GameViewer.Core.Config
{
    public static class EngineConfig
    {
        public static readonly string ConfigPath = Path.Combine(AppContext.BaseDirectory, "Config", "EngineSettings.json");
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { WriteIndented = true, PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        // Runtime snapshot: UI edits Pending only; restart applies all engine switches consistently.
        public static EngineSettings Current { get; } = Load();
        public static EngineSettings Pending { get; } = JsonSerializer.Deserialize<EngineSettings>(JsonSerializer.Serialize(Current, Options), Options);
        public static string LoadError { get; private set; }
        private static EngineSettings Load()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return new EngineSettings();
                var s = JsonSerializer.Deserialize<EngineSettings>(File.ReadAllText(ConfigPath), Options);
                if (s == null || s.Version != 1) throw new InvalidDataException("Unsupported engine settings version");
                s.Graphics ??= new GraphicsSettings(); s.Camera ??= new CameraSettings();
                s.PostProcessing ??= new PostProcessingSettings(); s.Diagnostics ??= new DiagnosticsSettings();
                if (!(s.Camera.Pitch >= 25f && s.Camera.Pitch <= 85f)) s.Camera.Pitch = null;
                if (!(s.Camera.Fov >= 15f && s.Camera.Fov <= 70f)) s.Camera.Fov = null;
                s.PostProcessing.MediumBloomStrength = Math.Clamp(s.PostProcessing.MediumBloomStrength, 0f, .5f);
                s.PostProcessing.HighBloomStrength = Math.Clamp(s.PostProcessing.HighBloomStrength, 0f, .5f);
                return s;
            }
            catch (Exception ex) { LoadError = ex.Message; Console.Error.WriteLine("Engine config: " + ex.Message); return new EngineSettings(); }
        }
        public static bool TrySave(out string error)
        {
            string temp = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
                File.WriteAllText(temp, JsonSerializer.Serialize(Pending, Options));
                File.Move(temp, ConfigPath, true); error = null; return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
        }
    }
}

namespace GameViewer.Core.Config
{
    public sealed class EngineSettings
    {
        public int Version { get; set; } = 1;
        public GraphicsSettings Graphics { get; set; } = new GraphicsSettings();
        public CameraSettings Camera { get; set; } = new CameraSettings();
        public PostProcessingSettings PostProcessing { get; set; } = new PostProcessingSettings();
        public DiagnosticsSettings Diagnostics { get; set; } = new DiagnosticsSettings();
    }
    public sealed class GraphicsSettings
    {
        public bool Enable3D { get; set; } = true;
        public bool EnableForestBackdrop { get; set; } = false;
        public bool Enable3DZone { get; set; } = false;
        public bool EnableSceneFramebuffer { get; set; } = false;
        public bool EnableGpuWater { get; set; } = false;
        public bool EnablePostProcessing { get; set; } = false;
        public bool Enable3DMonster { get; set; } = true;
        public bool EnablePbr { get; set; } = false;
        public bool EnableGlUi { get; set; } = true;
        public bool EnableDirectAtlas { get; set; } = false;
        public bool EnableTextCache { get; set; } = true;
        public bool EnablePanda { get; set; } = true;
    }
    public sealed class CameraSettings
    {
        public float? Pitch { get; set; }
        public float? Fov { get; set; }
    }
    public sealed class PostProcessingSettings
    {
        public float MediumBloomStrength { get; set; } = .12f;
        public float HighBloomStrength { get; set; } = .22f;
    }
    public sealed class DiagnosticsSettings
    {
        public bool EnablePerformanceLog { get; set; }
    }
}

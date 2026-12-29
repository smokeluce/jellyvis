namespace JellyVis.Host.Models;

public class WindowStateModel
{
    public string? MonitorId { get; set; }
    public bool IsFullscreen { get; set; }

    public double WindowedX { get; set; }
    public double WindowedY { get; set; }
    public double WindowedWidth { get; set; } = 200;
    public double WindowedHeight { get; set; } = 112.5;

    public double Opacity { get; set; } = 0.85;
    public bool Topmost { get; set; } = true;
    public double Margin { get; set; } = 20;

    public string? SelectedPreset { get; set; }
}
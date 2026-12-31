namespace Luno.Platform;

/// <summary>Features available to the app. Support does not guarantee permission,
/// a particular image format, or successful presentation on a given surface.</summary>
public readonly record struct PlatformCapabilities
{
    public bool Clipboard { get; init; }
    public bool FileClipboard { get; init; }
    public bool FileDragSource { get; init; }
    public bool FileDialogs { get; init; }
    public bool TrayIcon { get; init; }
    public bool Notifications { get; init; }
    public bool NativeImageDecoding { get; init; }
    public bool HarfBuzz { get; init; }
    public bool FriBidi { get; init; }
    public bool XShm { get; init; }
    public bool Metal { get; init; }
    public bool D3D11 { get; init; }
    public bool Vulkan { get; init; }
    public bool Accessibility { get; init; }
}

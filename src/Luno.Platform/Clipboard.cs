// Platform-independent text clipboard abstraction.

namespace Luno.Platform;

/// <summary>Reads and writes plain UTF-16 text on the system clipboard.</summary>
public interface IClipboard
{
    string ReadText();
    void WriteText(string text);
}

/// <summary>In-memory clipboard for headless tests and platforms without clipboard access.</summary>
public sealed class MemoryClipboard : IClipboard
{
    private string _text = string.Empty;

    public string ReadText() => _text;
    public void WriteText(string text) => _text = text ?? string.Empty;
}

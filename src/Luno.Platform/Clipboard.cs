// Platform-independent text clipboard abstraction.

namespace Luno.Platform;

/// <summary>Reads and writes plain UTF-16 text on the system clipboard.</summary>
public interface IClipboard
{
    string ReadText();
    void WriteText(string text);

    /// <summary>Absolute file paths when the backend supports a file clipboard.</summary>
    string[] ReadFiles() => [];
    bool WriteFiles(IReadOnlyList<string> paths) => false;
}

/// <summary>In-memory clipboard for headless tests and platforms without clipboard access.</summary>
public sealed class MemoryClipboard : IClipboard
{
    private string _text = string.Empty;

    public string ReadText() => _text;
    private string[] _files = [];
    public void WriteText(string text) { _files = []; _text = text ?? string.Empty; }
    public string[] ReadFiles() => [.. _files];
    public bool WriteFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return false;
        _files = [.. paths];
        _text = string.Empty;
        return true;
    }
}

// Replaceable execution backend for CPU band rendering (PLAN.md WebAssembly constraint #2).

namespace Luno.Raster;

/// <summary>Executes horizontal render bands sequentially or across worker threads.</summary>
public interface IRasterExecutor
{
    void RunBands(int bandCount, Action<int> renderBand);
}

/// <summary>Single-threaded executor for WebAssembly, tests, and small frames.</summary>
public sealed class SingleThreadExecutor : IRasterExecutor
{
    public static SingleThreadExecutor Instance { get; } = new();

    public void RunBands(int bandCount, Action<int> renderBand)
    {
        for (int i = 0; i < bandCount; i++)
        {
            renderBand(i);
        }
    }
}

/// <summary>Multi-core band executor backed by the .NET thread pool.</summary>
public sealed class ParallelBandExecutor : IRasterExecutor
{
    public static ParallelBandExecutor Instance { get; } = new();

    private static readonly ParallelOptions Options = new()
    {
        MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 8),
    };

    public void RunBands(int bandCount, Action<int> renderBand)
    {
        if (bandCount <= 1 || Options.MaxDegreeOfParallelism <= 1)
        {
            SingleThreadExecutor.Instance.RunBands(bandCount, renderBand);
            return;
        }
        Parallel.For(0, bandCount, Options, renderBand);
    }
}

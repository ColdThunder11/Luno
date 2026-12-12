using Luno.Testing;

namespace Luno.Reactive.Tests;

internal static class Program
{
    private static int Main()
    {
        ReactiveTests.Register();
        AfterFlushTests.Register();
        AsyncTests.Register();
        FeaturesTests.Register();
        OutsideTests.Register();
        RecoveryTests.Register();
        RobustTests.Register();
        SetTests.Register();
        StatesTests.Register();
        StoreTests.Register();
        return Test.Exit();
    }
}

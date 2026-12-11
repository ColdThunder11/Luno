// The tests of Luno.Reactive, ported from MyGo (MIT),
// internal/reactive: one file per Go test file, each registering its
// tests with Test.Run under the Go test names.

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

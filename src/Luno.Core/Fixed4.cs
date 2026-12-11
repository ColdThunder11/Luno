// Go's [4]T of references, as EffectOp.Images holds them: four inline,
// indexable slots backed by .NET's [InlineArray].

using System.Runtime.CompilerServices;

namespace Luno.Core;

[InlineArray(4)]
public struct Fixed4<T>
{
    private T _e0;
}

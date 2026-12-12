// Four inline, indexable references for EffectOp.Images, backed by [InlineArray].

using System.Runtime.CompilerServices;

namespace Luno.Core;

[InlineArray(4)]
public struct Fixed4<T>
{
    private T _e0;
}

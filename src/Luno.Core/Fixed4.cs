// Go's [4]T of pointers, as EffectOp.Images holds them: four slots,
// indexable. The BCL has no fixed-size generic tuple of references, so the
// port keeps this one struct.

namespace Luno.Core;

public struct Fixed4<T>
{
    T _e0;
    T _e1;
    T _e2;
    T _e3;

    public T this[int i]
    {
        get => i switch { 0 => _e0, 1 => _e1, 2 => _e2, _ => _e3 };
        set
        {
            switch (i)
            {
                case 0: _e0 = value; break;
                case 1: _e1 = value; break;
                case 2: _e2 = value; break;
                default: _e3 = value; break;
            }
        }
    }
}

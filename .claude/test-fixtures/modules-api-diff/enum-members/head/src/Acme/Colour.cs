using System;

namespace Acme
{
    public enum Colour
    {
        Green = 3,
        Blue = 4,
        [Obsolete("x", true)]
        Cyan = 8,
        Magenta = 16
    }

    public class Palette
    {
    }
}

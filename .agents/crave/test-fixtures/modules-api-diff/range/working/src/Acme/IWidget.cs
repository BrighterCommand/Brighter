using System;

namespace Acme
{
    /// <summary>A widget.</summary>
    public interface IWidget
    {
        string Name { get; }

        // Spins the widget.
        // Times is how often.
        void Spin(int times);
    }
}

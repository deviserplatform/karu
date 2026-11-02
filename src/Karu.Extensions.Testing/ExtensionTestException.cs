using Karu.Model.Diagnostics;

namespace Karu.Extensions.Testing;

/// <summary>Thrown by <see cref="ExtensionTestHost"/> when the model has errors, the assembly does not match the model,
/// a contract or entity is not known, or an extension call fails (design D13). <see cref="Diagnostics"/> holds the model
/// or matching diagnostics, in <c>karu validate</c> order; it is empty for the other failures.</summary>
public sealed class ExtensionTestException : Exception
{
    public ExtensionTestException(string message, IReadOnlyList<Diagnostic>? diagnostics = null) : base(message)
    {
        Diagnostics = diagnostics ?? [];
    }

    /// <summary>The diagnostics behind a failed <see cref="ExtensionTestHost.Load"/>; empty otherwise.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
}

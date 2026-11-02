namespace Karu.Data.Records;

/// <summary>
/// An extension failed during a save or a read (add-extension-sdk D8, business-rules \"Extension failures\"): an
/// <c>InvocationResult.Failure</c>, or a calculation result that does not fit its field. The transaction of the save is
/// rolled back, so nothing is written. <see cref="Failure"/> holds the details for the log and is never sent to a
/// client; the client sees <see cref="PublicMessage"/>.
/// </summary>
public sealed class ExtensionFailedException : Exception
{
    /// <param name="contract">The qualified contract name, e.g. <c>Catalogue.IsPremium</c>.</param>
    /// <param name="failure">The failure text, e.g. <c>Contract 'Catalogue.IsPremium' failed: boom</c>.</param>
    public ExtensionFailedException(string contract, string failure) : base(failure)
    {
        ArgumentException.ThrowIfNullOrEmpty(contract);
        ArgumentException.ThrowIfNullOrEmpty(failure);
        Contract = contract;
        Failure = failure;
    }

    /// <summary>The qualified contract name, e.g. <c>Catalogue.IsPremium</c>.</summary>
    public string Contract { get; }

    /// <summary>The failure text for the log (also <see cref="Exception.Message"/>).</summary>
    public string Failure { get; }

    /// <summary>The text a client may see: <c>"&lt;Contract&gt; failed."</c>.</summary>
    public string PublicMessage => $"{Contract} failed.";
}

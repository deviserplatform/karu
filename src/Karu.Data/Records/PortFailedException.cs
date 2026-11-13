namespace Karu.Data.Records;

/// <summary>
/// A command handler's port call timed out or the adapter failed (connector-ports D10). The transaction of the save is
/// rolled back, so nothing is written. <see cref="Failure"/> holds the redacted details for the log and is never sent to
/// a client; the client sees <see cref="PublicMessage"/>. Not an <see cref="ExtensionFailedException"/>: the runtime
/// answers 502 for this one and 500 for the other extension failures.
/// </summary>
public sealed class PortFailedException : Exception
{
    /// <param name="contract">The qualified contract name of the handler, e.g. <c>Customers.CheckTaxNumber</c>.</param>
    /// <param name="port">The qualified port, e.g. <c>Customers.TaxRegistry</c>.</param>
    /// <param name="failure">The failure text for the log (already redacted by the gateway).</param>
    /// <param name="requestId">The request id of the root write (empty when unknown).</param>
    public PortFailedException(string contract, string port, string failure, string? requestId = null) : base(failure)
    {
        ArgumentException.ThrowIfNullOrEmpty(contract);
        ArgumentException.ThrowIfNullOrEmpty(port);
        ArgumentException.ThrowIfNullOrEmpty(failure);
        Contract = contract;
        Port = port;
        Failure = failure;
        RequestId = requestId ?? "";
    }

    public string Contract { get; }
    public string Port { get; }
    /// <summary>The failure text for the log (also <see cref="Exception.Message"/>).</summary>
    public string Failure { get; }
    public string RequestId { get; }

    /// <summary>The text a client may see: <c>"The outside service &lt;Port&gt; failed; nothing was saved."</c>.</summary>
    public string PublicMessage => $"The outside service {Port} failed; nothing was saved.";
}

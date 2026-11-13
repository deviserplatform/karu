using System.Reflection;
using Karu.Extensions.Sdk;

namespace Karu.Extensions;

/// <summary>A port bound to its adapter instance (design D7): the qualified port name, the adapter, the setting keys it
/// declares with <see cref="PortSettingAttribute"/> and one <see cref="AdapterOperation"/> per declared operation, keyed
/// by operation name. Produced by the adapter matcher, consumed by the port gateway (design D8).</summary>
public sealed record BoundAdapter(
    string Port,
    PortAdapter Instance,
    IReadOnlyList<string> Settings,
    IReadOnlyDictionary<string, AdapterOperation> Operations);

/// <summary>The adapter method of one operation: <c>public Task&lt;TOut&gt; Op(TIn input, PortCallContext context)</c>,
/// with <see cref="Input"/> = TIn and <see cref="Output"/> = TOut.</summary>
public sealed record AdapterOperation(MethodInfo Method, Type Input, Type Output);

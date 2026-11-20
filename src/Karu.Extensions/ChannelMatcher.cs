using Karu.Extensions.Sdk;
using Karu.Metamodel.Infra;

namespace Karu.Extensions;

public enum ChannelProblemKind { Missing, Ambiguous, Abstract, NotPublic, NoParameterlessConstructor, NotCreatable, ReservedName }

/// <summary>One adapter that cannot be bound, neutral of diagnostic codes and YAML positions (the loader maps it to
/// KARU928 at the channel's <c>adapter</c> value).</summary>
public sealed record ChannelProblem(string Channel, string Adapter, ChannelProblemKind Kind, string Message);

/// <summary>The outcome of binding: every problem in channel order, and the adapter instances by channel name
/// (built-in adapters excluded; channels bound to the same class share its one instance).</summary>
public sealed record ChannelMatchResult(IReadOnlyList<ChannelProblem> Problems, IReadOnlyDictionary<string, INotificationChannel> Bound);

/// <summary>
/// Binds the adapters of <c>infra/notifications.yaml</c> to classes of the extension assemblies (add-notifications design
/// D9). For each channel whose adapter is not built in (<c>InAppChannel</c>, <c>LogChannel</c>), the classes whose simple
/// name equals the adapter name and that implement <see cref="INotificationChannel"/> are collected: exactly one must
/// exist, be non-abstract, public, with a public parameterless constructor. A built-in name is reserved: when a channel
/// binds it and an extension class implementing the contract carries that name, that is a problem too (the built-in
/// would be shadowed). Built-ins need no assembly.
/// </summary>
public static class ChannelMatcher
{
    static readonly string[] BuiltIn = [NotificationBindingDef.InAppAdapter, NotificationBindingDef.LogAdapter];

    public static bool IsBuiltIn(string adapter) => BuiltIn.Contains(adapter, StringComparer.Ordinal);

    /// <param name="requireAll">True: an adapter no class names is a problem. False (a project is not built or loadable and
    /// may hold it): such adapters are left unbound without a problem.</param>
    public static ChannelMatchResult Match(NotificationBindingDef binding, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll = true)
        => Match(binding, assemblies, requireAll, null);

    /// <summary>Reports each new instance to its lifetime owner, once even when several channels share its class.</summary>
    public static ChannelMatchResult Match(NotificationBindingDef binding, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll, Action<object>? onCreated, Func<Exception, string>? describeException = null)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(assemblies);
        var problems = new List<ChannelProblem>();
        var bound = new Dictionary<string, INotificationChannel>(StringComparer.Ordinal);
        var instances = new Dictionary<Type, INotificationChannel>();

        var byName = assemblies.SelectMany(a => a.Types)
            .Where(t => t.IsClass && !t.ContainsGenericParameters && typeof(INotificationChannel).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToLookup(t => t.Name, StringComparer.Ordinal);
        var candidates = byName.Select(g => g.Key).Where(n => !IsBuiltIn(n)).ToArray();

        foreach (var channel in binding.Channels)
        {
            var adapter = channel.Adapter;
            ChannelProblem Problem(ChannelProblemKind kind, string message) => new(channel.Name, adapter, kind, message);
            var matches = byName[adapter].ToArray();

            if (IsBuiltIn(adapter))
            {
                if (matches.Length > 0)
                    problems.Add(Problem(ChannelProblemKind.ReservedName,
                        $"'{adapter}' is a built-in adapter; rename the class."));
                continue;
            }
            if (matches.Length == 0)
            {
                if (requireAll)
                    problems.Add(Problem(ChannelProblemKind.Missing,
                        $"No class '{adapter}' implementing INotificationChannel was found in the extension projects"
                        + (UnknownFieldException.Suggest(adapter, candidates) is { } suggestion ? $" (did you mean '{suggestion}'?)." : ".")));
                continue;
            }
            if (matches.Length > 1)
            {
                problems.Add(Problem(ChannelProblemKind.Ambiguous,
                    $"'{adapter}' is found in {Places(matches, assemblies)}; rename one."));
                continue;
            }
            var type = matches[0];
            if (type.IsAbstract)
            {
                problems.Add(Problem(ChannelProblemKind.Abstract, Shape(adapter)));
                continue;
            }
            if (!type.IsVisible)
            {
                problems.Add(Problem(ChannelProblemKind.NotPublic, Shape(adapter)));
                continue;
            }
            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                problems.Add(Problem(ChannelProblemKind.NoParameterlessConstructor, Shape(adapter)));
                continue;
            }
            if (!instances.TryGetValue(type, out var instance))
            {
                try { instance = (INotificationChannel)Activator.CreateInstance(type)!; }
                catch (System.Reflection.TargetInvocationException e)
                {
                    var cause = e.InnerException ?? e;
                    problems.Add(Problem(ChannelProblemKind.NotCreatable,
                        $"{adapter} could not be created: {describeException?.Invoke(cause) ?? cause.Message}"));
                    continue;
                }
                instances.Add(type, instance);
                onCreated?.Invoke(instance);
            }
            bound.Add(channel.Name, instance);
        }
        return new ChannelMatchResult(problems, bound);
    }

    /// <summary>D4: <c>SmtpChannel must be a non-abstract class with a public parameterless constructor.</c> (abstract,
    /// not public, or no public parameterless constructor).</summary>
    static string Shape(string adapter) => $"{adapter} must be a non-abstract class with a public parameterless constructor.";

    /// <summary>D4: <c>Mail.Extensions and Chat.Extensions</c>: the projects holding the classes, or their full names when
    /// one project holds several.</summary>
    static string Places(Type[] matches, IReadOnlyList<ExtensionAssembly> assemblies)
    {
        var projects = matches.Select(t => assemblies.First(a => a.Types.Contains(t)).Name).ToArray();
        var names = projects.Distinct(StringComparer.Ordinal).Count() == projects.Length ? projects : matches.Select(t => t.FullName!).ToArray();
        return string.Join(", ", names[..^1]) + " and " + names[^1];
    }
}

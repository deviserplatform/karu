using Karu.Extensions.Sdk;
using Karu.Metamodel.Infra;

namespace Karu.Extensions.Ports;

/// <summary>A setting or secret an adapter needs and that has no value (KARU709, design D4/D5).</summary>
public sealed record MissingSetting(string Port, string Key, SettingSource Source, string Name)
{
    /// <summary>The KARU709 text; <paramref name="userSecretsId"/> is e.g. <c>karu-backoffice</c> (<see cref="UserSecretsId.For"/>).</summary>
    public string Message(string userSecretsId) => Source == SettingSource.Secret
        ? $"{Port} needs '{Key}' from the environment variable {Name}, which is not set; set it in the environment, or in Development run dotnet user-secrets set {Name} <value> --id {userSecretsId}."
        : $"{Port} needs '{Key}' from the configuration key {Name}, which has no value; set it in configuration, e.g. the environment variable {Name.Replace(":", "__")}.";
}

/// <summary>The resolved settings by qualified port, and the values still missing in binding-file order.</summary>
public sealed record SettingResolution(IReadOnlyDictionary<string, PortSettings> Values, IReadOnlyList<MissingSetting> Missing);

/// <summary>The user secrets store id of an application (<c>dotnet user-secrets set NAME value --id karu-backoffice</c>).</summary>
public static class UserSecretsId
{
    public static string For(string appName) => "karu-" + appName;
}

/// <summary>Resolves the settings the bound adapters declare they need (design D5). Pure: the lookups are given.</summary>
public static class SettingResolver
{
    /// <summary>
    /// <paramref name="needed"/> maps a qualified port to the setting keys its adapter declares; only those are read.
    /// A <c>setting</c> comes from <paramref name="configuration"/>; a <c>secret</c> from <paramref name="environment"/>, then
    /// <paramref name="userSecrets"/> (null outside Development). Null or empty is missing. Ports without a binding and
    /// needed keys the binding does not list are skipped (KARU931 reports them). Missing values come in file order.
    /// </summary>
    public static SettingResolution Resolve(ConnectorBindingDef binding,
        IReadOnlyDictionary<string, IReadOnlyList<string>> needed,
        Func<string, string?> configuration, Func<string, string?> environment, Func<string, string?>? userSecrets)
    {
        var values = new Dictionary<string, PortSettings>(StringComparer.Ordinal);
        var missing = new List<MissingSetting>();
        foreach (var port in binding.Bindings)
        {
            if (!needed.TryGetValue(port.Port, out var keys)) continue;
            var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var setting in port.Settings)
            {
                if (!keys.Contains(setting.Key)) continue;
                var value = setting.Source == SettingSource.Secret
                    ? NonEmpty(environment(setting.Name)) ?? (userSecrets == null ? null : NonEmpty(userSecrets(setting.Name)))
                    : NonEmpty(configuration(setting.Name));
                if (value == null) missing.Add(new MissingSetting(port.Port, setting.Key, setting.Source, setting.Name));
                else resolved[setting.Key] = value;
            }
            values[port.Port] = new PortSettings(resolved);
        }
        return new SettingResolution(values, missing);
    }

    static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}

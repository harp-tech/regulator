using System.Collections.Generic;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Harp.Regulator.Services;

/// <summary>
/// Represents a device registry, which declares the app registered for each device identity.
/// </summary>
internal sealed class DeviceRegistry
{
    /// <summary>
    /// Represents a registry in which no device is registered.
    /// </summary>
    public static readonly DeviceRegistry Empty = new(new Dictionary<int, RegistryDevice>(), string.Empty);

    static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    readonly IReadOnlyDictionary<int, RegistryDevice> devices;

    DeviceRegistry(IReadOnlyDictionary<int, RegistryDevice> devices, string source)
    {
        this.devices = devices;
        Source = source;
    }

    /// <summary>
    /// Gets a description of the source of the registry.
    /// </summary>
    public string Source { get; }

    /// <summary>
    /// Creates a registry from its YAML text.
    /// </summary>
    /// <param name="text">The YAML text of the registry.</param>
    /// <param name="source">A description of the source of the text.</param>
    /// <returns>The registry declared by the text.</returns>
    /// <exception cref="YamlException">The text is not a valid YAML document.</exception>
    public static DeviceRegistry Parse(string text, string source)
    {
        var document = Deserializer.Deserialize<RegistryDocument?>(text);
        return new DeviceRegistry(document?.Devices ?? new(), source);
    }

    /// <summary>
    /// Returns the app registered for the specified device identity, or <see langword="null"/> if
    /// no app is registered for it.
    /// </summary>
    public DeviceApp? FindApp(int whoAmI)
    {
        return devices.TryGetValue(whoAmI, out var device) && device.App is not null
            ? new DeviceApp(device.App.Type, device.App.Package)
            : null;
    }

    class RegistryDocument
    {
        public Dictionary<int, RegistryDevice>? Devices { get; set; }
    }

    class RegistryDevice
    {
        public string Name { get; set; } = string.Empty;

        public RegistryApp? App { get; set; }
    }

    class RegistryApp
    {
        public string? Type { get; set; }

        public string? Package { get; set; }
    }
}

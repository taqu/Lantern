using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Lantern.Core.Search;
using Lantern.Crawling;
using Lantern.Embedding;
using Lantern.Infrastructure.Search;
using Lantern.Web;
using Microsoft.Extensions.Configuration;

namespace Lantern.IntegrationTests.Configuration;

[Trait("Category", "Unit")]
public sealed class ConfigurationReferenceTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly (string Section, Type Type)[] OptionSections =
        new[] { typeof(Program), typeof(HybridSearchOptions), typeof(FileCrawlingOptions),
                typeof(MeilisearchOptions), typeof(EmbeddingOptions) }
            .SelectMany(type => type.Assembly.GetTypes())
            .Select(type => (Section: type.GetField("SectionName", BindingFlags.Public | BindingFlags.Static),
                Type: type))
            .Where(pair => pair.Section?.IsLiteral == true && pair.Section.FieldType == typeof(string))
            .Select(pair => ((string)pair.Section!.GetRawConstantValue()!, pair.Type))
            .ToArray();

    [Theory]
    [InlineData("configuration.md")]
    [InlineData("configuration.ja.md")]
    public void Reference_MatchesRuntimeOptionsAndShippedTemplate(string filename)
    {
        string rawTemplate = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config", "appsettings.example.json"));
        IConfiguration configuration = Parse(rawTemplate);
        var expected = Inventory(configuration);
        string markdown = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", filename));
        var rows = Regex.Matches(markdown, @"^\| `([\w:._]+)` \| (\S+) \| `([^`]+)` \| [^\r\n]+ \| `([^`]+)` \|\r?$",
                RegexOptions.Multiline)
            .ToDictionary(row => row.Groups[1].Value, StringComparer.Ordinal);

        Assert.Equal(expected.Keys.Order(), rows.Keys.Order());
        foreach (var (key, definition) in expected)
        {
            var cells = rows[key].Groups;
            Assert.Equal(definition.Kind, cells[2].Value);
            string defaultValue = cells[3].Value;
            if (definition.Default == "dynamic") Assert.Equal("dynamic", defaultValue);
            else Assert.True(JsonNode.DeepEquals(JsonNode.Parse(definition.Default), JsonNode.Parse(defaultValue)),
                $"{key} default should be {definition.Default}, got {defaultValue}");

            var example = JsonNode.Parse(cells[4].Value);
            AssertExampleType(key, definition.Type, example);
        }

        ValidateScenario(configuration, expected);
        var scenarios = Regex.Matches(markdown, "```json\\r?\\n([\\s\\S]*?)\\r?\\n```");
        Assert.Equal(8, scenarios.Count);
        foreach (Match scenario in scenarios)
        {
            string json = scenario.Groups[1].Value;
            ValidateScenario(Parse(rawTemplate, json), expected);
        }
    }

    [Fact]
    public void InvalidDocumentationValuesFailValidation()
    {
        var inventory = Inventory(Parse("{}"));
        Assert.ThrowsAny<Exception>(() => ValidateScenario(Parse("""{"Embedding":{"Port":"bad"}}"""), inventory));
        Assert.ThrowsAny<Exception>(() => ValidateScenario(Parse("""{"Embedding":{"Port":65536}}"""), inventory));
        Assert.ThrowsAny<Exception>(() => ValidateScenario(Parse("""{"Mcp":{"AccessMode":"Public"}}"""), inventory));
        Assert.ThrowsAny<Exception>(() => ValidateScenario(Parse("""{"Mcp":{"AccessModes":"Disabled"}}"""), inventory));
    }

    private static IConfiguration Parse(params string[] sources)
    {
        var builder = new ConfigurationBuilder();
        foreach (string source in sources)
            builder.AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(source)));
        return builder.Build();
    }

    private sealed record Setting(Type Type, string Kind, string Default);

    private static Dictionary<string, Setting> Inventory(IConfiguration configuration)
    {
        // These settings are read directly or come from an open-ended framework section.
        var settings = new Dictionary<string, Setting>
        {
            ["AllowedHosts"] = new(typeof(string), "string", JsonSerializer.Serialize(configuration["AllowedHosts"])),
            ["Urls"] = new(typeof(string), "string", JsonSerializer.Serialize(configuration["Urls"])),
            ["Logging:LogLevel:Default"] = new(typeof(string), "string", JsonSerializer.Serialize(configuration["Logging:LogLevel:Default"])),
            ["Logging:LogLevel:Microsoft.AspNetCore"] = new(typeof(string), "string", JsonSerializer.Serialize(configuration["Logging:LogLevel:Microsoft.AspNetCore"])),
            ["Security:RequireHttps"] = new(typeof(bool), "bool", configuration.GetValue<bool>("Security:RequireHttps") ? "true" : "false"),
            ["Security:TrustedProxies"] = new(typeof(string), "string", JsonSerializer.Serialize(configuration["Security:TrustedProxies"] ?? "")),
            ["ForwardedHeaders_Enabled"] = new(typeof(bool), "bool", "false"),
            ["Storage:DatabasePath"] = new(typeof(string), "string", "dynamic"),
            ["Storage:DataProtectionKeysPath"] = new(typeof(string), "string", "dynamic"),
            ["DevAdmin:Username"] = new(typeof(string), "string", "null"),
            ["DevAdmin:Password"] = new(typeof(string), "string", "null"),
            ["LANTERN_ADMIN_USERNAME"] = new(typeof(string), "string", "null"),
            ["LANTERN_ADMIN_PASSWORD"] = new(typeof(string), "string", "null")
        };

        void AddProperties(Type type, object? options, string section)
        {
            foreach (var property in type.GetProperties().Where(property => property.CanWrite))
            {
                string key = $"{section}:{property.Name}";
                Type propertyType = property.PropertyType;
                var value = options == null ? null : property.GetValue(options);
                Type underlying = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
                string? kind = underlying switch
                {
                    _ when underlying == typeof(string) => "string",
                    _ when underlying == typeof(bool) => "bool",
                    _ when underlying == typeof(int) => "int",
                    _ when underlying == typeof(uint) => "uint",
                    _ when underlying == typeof(double) => "double",
                    _ when underlying.IsEnum => "enum",
                    _ when underlying == typeof(List<string>) || underlying == typeof(string[]) => "string[]",
                    _ => null
                };
                if (kind == null)
                {
                    AddProperties(propertyType, value, key);
                    continue;
                }
                if (underlying != propertyType) kind += "?";
                string defaultValue = key is "MeilisearchProcess:ExecutablePath" or "MeilisearchProcess:DataDirectory"
                    or "MeilisearchProcess:MasterKeyFile" or "SecretStore:Directory"
                    ? "dynamic" : JsonSerializer.Serialize(value, Json);
                settings.Add(key, new Setting(propertyType, kind, defaultValue));
            }
        }

        foreach (var (section, type) in OptionSections)
            AddProperties(type, configuration.GetSection(section).Get(type) ?? Activator.CreateInstance(type), section);
        return settings;
    }

    private static void AssertExampleType(string key, Type type, JsonNode? node)
    {
        Assert.NotNull(node);
        var value = node.Deserialize(type, Json);
        if (type.IsEnum) Assert.True(Enum.IsDefined(type, value!), $"{key} uses an undefined enum value");
    }

    private static void ValidateScenario(IConfiguration configuration, Dictionary<string, Setting> keys)
    {
        foreach (var (key, value) in configuration.AsEnumerable())
        {
            if (key.StartsWith("Logging:", StringComparison.Ordinal) || key.StartsWith("Kestrel:", StringComparison.Ordinal))
                continue;
            if (keys.TryGetValue(key, out var setting))
            {
                if (value != null && setting.Kind != "string[]")
                    _ = configuration.GetValue(setting.Type, key);
                continue;
            }
            if (key == "Logging" || key == "Kestrel" ||
                value == null && keys.Keys.Any(known => known.StartsWith(key + ":", StringComparison.Ordinal)))
                continue;
            if (keys.TryGetValue(key[..Math.Max(0, key.LastIndexOf(':'))], out var array) &&
                array.Kind == "string[]" && int.TryParse(key.Split(':')[^1], out _))
                continue;
            Assert.Fail($"Unknown configuration key: {key}");
        }

        foreach (var (section, type) in OptionSections)
        {
            object options = configuration.GetSection(section).Get(type, binder => binder.ErrorOnUnknownConfiguration = true)
                ?? Activator.CreateInstance(type)!;
            var validate = type.GetMethod("GetValidationError", Type.EmptyTypes);
            Assert.Null(validate?.Invoke(options, null));
        }
    }
}

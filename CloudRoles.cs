#nullable enable
using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OsLib;

internal static class CloudRoles
{
	internal static string LiveData(JObject config) => (string?)config["LiveDataCloud"] ?? (string?)config["LiveCloud"]
		?? (string?)(config["DefaultCloudOrder"] as JArray)?.FirstOrDefault()
		?? throw new InvalidOperationException("LiveDataCloud and LiveCloud are unset and DefaultCloudOrder has no first provider.");
	// Expose the canonical live-data key to direct Os.Config consumers, too.
	internal static JObject WithLiveDataAlias(JObject config)
	{
		if (config.ContainsKey("LiveDataCloud") || !config.TryGetValue("LiveCloud", out var legacy))
			return config;
		return new JObject(config) { ["LiveDataCloud"] = legacy.DeepClone() };
	}
	internal static string? LiveMedia(JObject config) => (string?)config["LiveMediaCloud"];
	internal static string? TestData(JObject config) => (string?)config["TestDataCloud"];
	internal static string? TestMedia(JObject config) => (string?)config["TestMediaCloud"];
	internal static string Root(JObject config, string provider)
	{
		var cloud = config["Cloud"] as JObject;
		var value = cloud?.Properties().FirstOrDefault(p => p.Name.Equals(provider, StringComparison.OrdinalIgnoreCase))?.Value;
		if (value?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)value)) return value.Value<string>()!;
		throw new InvalidOperationException($"Cloud.{provider} is not configured. Configured Cloud entries: {Names(config)}");
	}
	internal static void Validate(JObject config)
	{
		var liveKey = config.ContainsKey("LiveDataCloud") ? "LiveDataCloud" : "LiveCloud";
		foreach (var key in new[] { liveKey, "LiveMediaCloud", "TestDataCloud", "TestMediaCloud" })
		{
			if (!config.TryGetValue(key, out var value)) continue;
			var root = value.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)value) ? (config["Cloud"] as JObject)?[value.Value<string>()!] : null;
			if (root?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)root))
				throw new InvalidOperationException($"{key} must name a configured Cloud entry; got '{value}'. Configured Cloud entries: {Names(config)}");
		}
	}
	private static string Names(JObject config) => string.Join(", ", (config["Cloud"] as JObject)?.Properties().Select(p => p.Name) ?? Array.Empty<string>());
}

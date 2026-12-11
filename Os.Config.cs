using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
namespace OsLib
{
	public static partial class Os
	{
		// Keep run-scoped switches independent of configuration and filesystem startup.
		// The runtime snapshot and temporary-directory probe still initialize together,
		// once, on first access to a configured runtime property.
		private static OsRuntimeSnapshot runtime => RuntimeState.Value;
		private static class RuntimeState
		{
			internal static readonly OsRuntimeSnapshot Value;
			static RuntimeState()
			{
				Value = OsRuntimeSnapshot.Create();
				ValidateTempDir();
			}
		}
		public static dynamic Config => runtime.Config;
		/// <summary>Explicit live provider, falling back to the first preference.</summary>
		public static string LiveDataCloud => CloudRoles.LiveData(runtime.Config);
		public static string LiveCloud => LiveDataCloud;
		/// <summary>Optional test provider; null means no role was configured.</summary>
#nullable enable
		public static string? TestDataCloud => CloudRoles.TestData(runtime.Config);
		public static string? TestCloud => TestDataCloud;
		public static string? LiveMediaCloud => CloudRoles.LiveMedia(runtime.Config);
		public static string? TestMediaCloud => CloudRoles.TestMedia(runtime.Config);
#nullable restore
		/// <summary>Resolve a configured provider root, with a diagnostic for missing keys.</summary>
		public static RaiPath CloudRoot(string provider) => new RaiPath(CloudRoles.Root(runtime.Config, provider));
		public static bool IsConfigLoaded => runtime.IsConfigLoaded;
		public static string ConfigFileFullName => runtime.ConfigFileFullName;
		/// <summary>
		/// Gets the configured temporary directory as a validated <see cref="RaiPath"/>.
		/// First configured-runtime access fails fast if a temporary file cannot be
		/// created in this directory.
		/// </summary>
		public static RaiPath TempDir => runtime.TempDir;
		/// <summary>
		/// Fails fast during first configured-runtime initialization unless the configured
		/// temporary directory can create, observe, and remove an OsLib temporary file.
		/// The configured value is never replaced or mutated by this probe.
		/// </summary>
		private static void ValidateTempDir()
		{
			TmpFile probe = null;
			try
			{
				var configuredTempDir = runtime.TempDir;
				configuredTempDir.mkdir();
				probe = new TmpFile(configuredTempDir, ".oslib-write-probe-" + Guid.NewGuid().ToString("N"), "tmp");
				probe.create();
				if (!probe.Exists())
					throw new InvalidOperationException("The temporary-file probe did not materialize.");
				probe.rm();
			}
			catch (Exception ex)
			{
				throw new InvalidOperationException(
					$"Configured Os.TempDir '{runtime.TempDir.FullPath}' is not writable as a temporary-file directory.", ex);
			}
			finally
			{
				try { probe?.rm(); }
				catch { }
			}
		}
		internal static bool IsCloudPath(string path) => runtime.IsCloudPath(path);
		/// <summary>
		/// Returns whether a file or directory path is the configured temporary
		/// directory or one of its descendants. Used to reject temporary-object
		/// moves into cloud-backed trees before either path is mutated.
		/// </summary>
		internal static bool IsTempPath(string path)
		{
			if (string.IsNullOrWhiteSpace(path)) return false;
			try
			{
				var candidate = System.IO.Path.GetFullPath(NormSeperator(path));
				var tempRoot = runtime.TempDir.Path;
				var rootWithoutSeparator = tempRoot.TrimEnd(DIR[0]);
				var comparison = Type == OsType.Windows
					? StringComparison.OrdinalIgnoreCase
					: StringComparison.Ordinal;
				return candidate.Equals(rootWithoutSeparator, comparison) ||
					candidate.StartsWith(tempRoot, comparison);
			}
			catch
			{
				return false;
			}
		}
		private sealed class OsRuntimeSnapshot
		{
			private readonly Lazy<RaiPath> userHomeDir;
			private readonly Lazy<RaiPath> appRootDir;
			private readonly Lazy<RaiPath> tempDir;
			private readonly Lazy<RaiPath> localBackupDir;
			private readonly IReadOnlyList<string> cloudRoots;
			private OsRuntimeSnapshot(
				JObject config,
				bool isConfigLoaded,
				string configFileFullName,
				string userHomeDirText,
				string appRootDirText,
				string tempDirText,
				string localBackupDirText,
				IReadOnlyList<string> cloudRoots)
			{
				Config = CloudRoles.WithLiveDataAlias(config);
				IsConfigLoaded = isConfigLoaded;
				ConfigFileFullName = configFileFullName;
				UserHomeDirText = userHomeDirText;
				AppRootDirText = appRootDirText;
				TempDirText = tempDirText;
				LocalBackupDirText = localBackupDirText;
				this.cloudRoots = cloudRoots;
				userHomeDir = new Lazy<RaiPath>(() => new RaiPath(UserHomeDirText));
				appRootDir = new Lazy<RaiPath>(() => new RaiPath(AppRootDirText));
				tempDir = new Lazy<RaiPath>(() => new RaiPath(TempDirText));
				localBackupDir = new Lazy<RaiPath>(() =>
					string.IsNullOrWhiteSpace(LocalBackupDirText) ? null : new RaiPath(LocalBackupDirText));
			}
			internal JObject Config { get; }
			internal bool IsConfigLoaded { get; }
			internal string ConfigFileFullName { get; }
			internal string UserHomeDirText { get; }
			internal string AppRootDirText { get; }
			internal string TempDirText { get; }
			internal string LocalBackupDirText { get; }
			internal RaiPath UserHomeDir => userHomeDir.Value;
			internal RaiPath AppRootDir => appRootDir.Value;
			internal RaiPath TempDir => tempDir.Value;
			internal RaiPath LocalBackupDir => localBackupDir.Value;
			internal bool IsCloudPath(string path)
			{
				if (!IsConfigLoaded || string.IsNullOrWhiteSpace(path) || cloudRoots.Count == 0)
					return false;
				try
				{
					var normalized = NormalizeConfiguredDirectory(path, UserHomeDirText, AppRootDirText);
					var comparison = Type == OsType.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
					return ConfiguredCloudPaths.Contains(cloudRoots, normalized, comparison);
				}
				catch
				{
					return false;
				}
			}
			internal static OsRuntimeSnapshot Create()
			{
				var userHomeDirText = ResolveUserHomeDirText();
				var appRootDirText = ensureTrailingDirSeparator(Directory.GetCurrentDirectory());
				var configFileFullName = ResolveBootstrapConfigPath(userHomeDirText, appRootDirText);
				var isConfigLoaded = false;
				JObject config;
				string tempDirText;
				try
				{
					config = JsonConvert.DeserializeObject<JObject>(File.ReadAllText(configFileFullName))
						?? throw new InvalidOperationException("Config file did not contain a JSON object.");
					tempDirText = null;
					isConfigLoaded = true;
				}
				catch
				{
					tempDirText = ensureTrailingDirSeparator(Path.GetTempPath());
					config = JObject.FromObject(new { TempDir = tempDirText });
				}
				CloudRoles.Validate(config);
				if (isConfigLoaded)
				{
					try
					{
						tempDirText = NormalizeConfiguredDirectory(config["TempDir"]?.ToString()
							?? throw new ArgumentNullException("TempDir missing"), userHomeDirText, appRootDirText);
					}
					catch
					{
						tempDirText = ensureTrailingDirSeparator(Path.GetTempPath());
						config = JObject.FromObject(new { TempDir = tempDirText });
						isConfigLoaded = false;
					}
				}
				var localBackupDirText = NormalizeOptionalConfiguredDirectory(
					config["LocalBackupDir"]?.ToString(),
					userHomeDirText,
					appRootDirText);
				var cloudRoots = GetCloudRoots(config, userHomeDirText, appRootDirText);
				return new OsRuntimeSnapshot(
					config,
					isConfigLoaded,
					configFileFullName,
					userHomeDirText,
					appRootDirText,
					tempDirText,
					localBackupDirText,
					cloudRoots);
			}
			private static IReadOnlyList<string> GetCloudRoots(JObject config, string userHomeDirText, string appRootDirText)
			{
				return ConfiguredCloudPaths.Read(config,
					value => NormalizeConfiguredDirectory(value, userHomeDirText, appRootDirText),
					Type == OsType.Windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
			}
			private static string ResolveBootstrapConfigPath(string userHomeDirText, string appRootDirText)
			{
				return NormalizeConfiguredFileName(DefaultConfigFileLocation, userHomeDirText, appRootDirText);
			}
			private static string ResolveUserHomeDirText()
			{
				string resolved = Type == OsType.Windows
					? ensureTrailingDirSeparator(Environment.GetEnvironmentVariable("USERPROFILE"))
					: ensureTrailingDirSeparator(Environment.GetEnvironmentVariable("HOME"));
				if (string.IsNullOrWhiteSpace(resolved) && Type == OsType.Windows)
				{
					var homeDrive = Environment.GetEnvironmentVariable("HOMEDRIVE");
					var homePath = ensureTrailingDirSeparator(Environment.GetEnvironmentVariable("HOMEPATH"));
					if (!string.IsNullOrEmpty(homeDrive) && !string.IsNullOrEmpty(homePath))
						resolved = NormSeperator(homeDrive + homePath);
				}
				if (string.IsNullOrEmpty(resolved))
					resolved = ensureTrailingDirSeparator(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ?? string.Empty);
				if (string.IsNullOrWhiteSpace(resolved))
					LogWarningOnce<OsDiagnosticsLogScope>("fallback:userhome:empty", "User home directory could not be resolved.");
				return resolved;
			}
			private static string NormalizeOptionalConfiguredDirectory(string value, string userHomeDirText, string appRootDirText)
			{
				return string.IsNullOrWhiteSpace(value)
					? null
					: NormalizeConfiguredDirectory(value, userHomeDirText, appRootDirText);
			}
			private static string NormalizeConfiguredDirectory(string value, string userHomeDirText, string appRootDirText)
			{
				return ensureTrailingDirSeparator(NormalizeConfiguredPath(value, userHomeDirText, appRootDirText));
			}
			private static string NormalizeConfiguredFileName(string value, string userHomeDirText, string appRootDirText)
			{
				return NormalizeConfiguredPath(value, userHomeDirText, appRootDirText);
			}
			private static string NormalizeConfiguredPath(string value, string userHomeDirText, string appRootDirText)
			{
				if (string.IsNullOrWhiteSpace(value)) return value;
				var normalized = NormSeperator(value.Trim());
				if (normalized == "~") return userHomeDirText;
				var homePrefix = "~" + DIR;
				if (normalized.StartsWith(homePrefix, StringComparison.Ordinal))
					return userHomeDirText + normalized.Substring(homePrefix.Length);
				if (normalized == ".") return appRootDirText;
				var appRootPrefix = "." + DIR;
				if (normalized.StartsWith(appRootPrefix, StringComparison.Ordinal))
					return appRootDirText + normalized.Substring(appRootPrefix.Length);
				return NormSeperator(Path.GetFullPath(normalized));
			}
		}
	}
}

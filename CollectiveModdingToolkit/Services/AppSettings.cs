/*
 *
 * Collective Modding Toolkit
 * Copyright (C) 2024, 2025, 2026  wxMichael
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, see <https://www.gnu.org/licenses/>.
 *
 */

using System;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.Games;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CollectiveModdingToolkit.Services;

/// <summary>
///     User settings, saved to <c>settings.json</c> in the app data folder whenever one changes.
/// </summary>
/// <remarks>
///     Loading is forgiving: a missing, corrupt or hand-edited file never stops the app. Each value is read on its own,
///     so one bad value only resets that value. Unknown keys are dropped the next time the file is saved.
/// </remarks>
public sealed partial class AppSettings : ObservableObject
{
	private static readonly JsonWriterOptions WriterOptions = new()
	{
		IndentCharacter = '\t',
		IndentSize = 1,
		Indented = true,
	};

	/// <summary>True while values are being loaded, so loading doesn't trigger saves.</summary>
	private bool _loading;

	public static AppSettings Current { get; private set; } = new();

	[ObservableProperty] public partial LogLevel LogLevel { get; set; } = LogLevel.Info;

	/// <summary>
	///     The game to mod, by name. See <see cref="GameVariant" /> for its variant. Saved as "game".
	/// </summary>
	[ObservableProperty]
	public partial string Game { get; set; } = "Fallout 4";

	/// <summary>
	///     The variant of <see cref="Game" /> to force: null detects it, <see cref="GameCatalog.NoVariant" /> forces
	///     the game itself, and a variant's name forces that variant. Saved as "gameVariant".
	/// </summary>
	[ObservableProperty]
	public partial string? GameVariant { get; set; }

	/// <summary>The install folder the user picked, or null to use the first one found. Saved as "gameInstallPath".</summary>
	[ObservableProperty]
	public partial string? GameInstallPath { get; set; }

	/// <summary>Every manually-added install path. Saved as "customInstalls".</summary>
	[ObservableProperty]
	public partial ImmutableList<CustomInstall> CustomInstalls { get; set; } = [];

	/// <summary>Check Nexus Mods for a newer version when the app starts.</summary>
	[ObservableProperty]
	public partial bool CheckForUpdates { get; set; } = true;

	/// <summary>When the last successful update check finished, to limit automatic checks.</summary>
	[ObservableProperty]
	public partial DateTimeOffset? LastUpdateCheck { get; set; }

	/// <summary>The newest version found by the last successful update check.</summary>
	[ObservableProperty]
	public partial string? LatestVersion { get; set; }

	/// <summary>Downgrader: keep backups of the files being replaced.</summary>
	[ObservableProperty]
	public partial bool DowngraderKeepBackups { get; set; } = true;

	/// <summary>Downgrader: delete downloaded delta patches after use.</summary>
	[ObservableProperty]
	public partial bool DowngraderDeleteDeltas { get; set; } = true;

	// Scanner options. Each is saved as "scanner<Name>".
	[ObservableProperty] public partial bool ScanOverviewIssues { get; set; } = true;
	[ObservableProperty] public partial bool ScanWrongFormat { get; set; } = true;
	[ObservableProperty] public partial bool ScanLoosePrevis { get; set; } = true;
	[ObservableProperty] public partial bool ScanJunkFiles { get; set; } = false;
	[ObservableProperty] public partial bool ScanProblemOverrides { get; set; } = true;
	[ObservableProperty] public partial bool ScanRaceSubgraphs { get; set; } = false;
	[ObservableProperty] public partial bool ScanTextureIssues { get; set; } = true;
	[ObservableProperty] public partial bool ScanMaterialIssues { get; set; } = true;
	[ObservableProperty] public partial bool ScanModuleIssues { get; set; } = true;
	[ObservableProperty] public partial bool ScanBestPractices { get; set; } = false;
	[ObservableProperty] public partial bool ScanGameSettings { get; set; } = true;
	[ObservableProperty] public partial bool ScanModSettings { get; set; } = true;
	[ObservableProperty] public partial bool ScanBadModFiles { get; set; } = true;
	[ObservableProperty] public partial bool ScanReadArchives { get; set; } = true;
	[ObservableProperty] public partial bool ScanBaseGame { get; set; } = false;
	[ObservableProperty] public partial bool ScanDLC { get; set; } = false;
	[ObservableProperty] public partial bool ScanCC { get; set; } = false;

	/// <summary>Kinds of problem the scanner leaves out of its results. Saved as "scannerDisabledProblems".</summary>
	[ObservableProperty]
	public partial ImmutableHashSet<ProblemType> ScanDisabledProblems { get; set; } = [];

	/// <summary>Junk file names and extensions the scanner ignores. Saved as "scannerDisabledJunk".</summary>
	[ObservableProperty]
	public partial ImmutableHashSet<string> ScanDisabledJunk { get; set; } = [];

	public void RememberInstall(string game, string? variant, string path)
	{
		CustomInstall entry = new(game, variant, path);
		var existing = CustomInstalls.FirstOrDefault(c => c.Matches(game, path));
		if (existing == entry) return;

		CustomInstalls = existing == null ? CustomInstalls.Add(entry) : CustomInstalls.Replace(existing, entry);
	}

	public void ForgetInstall(string game, string path) =>
		CustomInstalls = CustomInstalls.RemoveAll(c => c.Matches(game, path));

	public bool IsJunkEnabled(string pattern) => !ScanDisabledJunk.Contains(pattern);

	public void SetJunkEnabled(string pattern, bool enabled) =>
		ScanDisabledJunk = enabled ? ScanDisabledJunk.Remove(pattern) : ScanDisabledJunk.Add(pattern);

	public bool IsProblemEnabled(ProblemType type) => !ScanDisabledProblems.Contains(type);

	public void SetProblemEnabled(ProblemType type, bool enabled) =>
		ScanDisabledProblems = enabled ? ScanDisabledProblems.Remove(type) : ScanDisabledProblems.Add(type);

	partial void OnLogLevelChanged(LogLevel value) => Log.Level = value;

	/// <summary>Every property is a persisted setting, so any change saves.</summary>
	protected override void OnPropertyChanged(PropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		Save();
	}

	/// <summary>Reads settings from disk into <see cref="Current" />. Never throws.</summary>
	internal static AppSettings Load()
	{
		AppSettings settings = new() { _loading = true };
		try
		{
			if (File.Exists(AppPaths.SettingsFile))
			{
				using var document = JsonDocument.Parse(File.ReadAllText(AppPaths.SettingsFile),
					new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
				if (document.RootElement.ValueKind == JsonValueKind.Object)
				{
					var root = document.RootElement;
					if (TryReadEnum(root, "logLevel", out LogLevel level))
						settings.LogLevel = level;

					if (TryReadString(root, "game", out var game))
						settings.Game = game;

					if (TryReadString(root, "gameVariant", out var gameVariant))
						settings.GameVariant = gameVariant;

					if (TryReadString(root, "gameInstallPath", out var installPath))
						settings.GameInstallPath = installPath;

					if (root.TryGetProperty("customInstalls", out var installs) &&
					    installs.ValueKind == JsonValueKind.Array)
						settings.CustomInstalls = installs.EnumerateArray()
							.Where(static e => e.ValueKind == JsonValueKind.Object)
							.Select(static e => (Game: TryReadString(e, "game", out var g) ? g : null,
								Variant: TryReadString(e, "variant", out var v) ? v : null,
								Path: TryReadString(e, "path", out var p) ? p : null))
							.Where(static c => c.Game != null && c.Path != null)
							.Select(static c => new CustomInstall(c.Game!, c.Variant, c.Path!))
							.ToImmutableList();

					if (TryReadBool(root, "checkForUpdates", out var checkUpdates))
						settings.CheckForUpdates = checkUpdates;

					if (TryReadDate(root, "lastUpdateCheck", out var lastCheck))
						settings.LastUpdateCheck = lastCheck;

					if (TryReadString(root, "latestVersion", out var latest))
						settings.LatestVersion = latest;

					if (TryReadBool(root, "downgraderKeepBackups", out var dgKeepBackups))
						settings.DowngraderKeepBackups = dgKeepBackups;

					if (TryReadBool(root, "downgraderDeleteDeltas", out var dgDeleteDeltas))
						settings.DowngraderDeleteDeltas = dgDeleteDeltas;

					if (TryReadBool(root, "scannerOverviewIssues", out var scanOverview))
						settings.ScanOverviewIssues = scanOverview;

					if (TryReadBool(root, "scannerWrongFormat", out var scanFormat))
						settings.ScanWrongFormat = scanFormat;

					if (TryReadBool(root, "scannerLoosePrevis", out var scanPrevis))
						settings.ScanLoosePrevis = scanPrevis;

					if (TryReadBool(root, "scannerJunkFiles", out var scanJunk))
						settings.ScanJunkFiles = scanJunk;

					if (TryReadBool(root, "scannerProblemOverrides", out var scanOverrides))
						settings.ScanProblemOverrides = scanOverrides;

					if (TryReadBool(root, "scannerRaceSubgraphs", out var scanRace))
						settings.ScanRaceSubgraphs = scanRace;

					if (TryReadBool(root, "scannerTextureIssues", out var scanTextures))
						settings.ScanTextureIssues = scanTextures;

					if (TryReadBool(root, "scannerMaterialIssues", out var scanMaterials))
						settings.ScanMaterialIssues = scanMaterials;

					if (TryReadBool(root, "scannerModuleIssues", out var scanModules))
						settings.ScanModuleIssues = scanModules;

					if (TryReadBool(root, "scannerBestPractices", out var scanBest))
						settings.ScanBestPractices = scanBest;

					if (TryReadBool(root, "scannerGameSettings", out var scanGameSettings))
						settings.ScanGameSettings = scanGameSettings;

					if (TryReadBool(root, "scannerModSettings", out var scanModSettings))
						settings.ScanModSettings = scanModSettings;

					if (TryReadBool(root, "scannerBadModFiles", out var scanBadModFiles))
						settings.ScanBadModFiles = scanBadModFiles;

					if (TryReadBool(root, "scannerReadArchives", out var scanArchives))
						settings.ScanReadArchives = scanArchives;

					if (TryReadBool(root, "scannerBaseGame", out var scanBase))
						settings.ScanBaseGame = scanBase;

					if (TryReadBool(root, "scannerDLC", out var scanDLC))
						settings.ScanDLC = scanDLC;

					if (TryReadBool(root, "scannerCC", out var scanCC))
						settings.ScanCC = scanCC;

					if (root.TryGetProperty("scannerDisabledJunk", out var disabledJunk) &&
					    disabledJunk.ValueKind == JsonValueKind.Array)
						settings.ScanDisabledJunk = disabledJunk.EnumerateArray()
							.Where(static e => e.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(e.GetString()))
							.Select(static e => e.GetString()!)
							.ToImmutableHashSet();

					if (root.TryGetProperty("scannerDisabledProblems", out var disabled) &&
					    disabled.ValueKind == JsonValueKind.Array)
						settings.ScanDisabledProblems = disabled.EnumerateArray()
							.Where(static e => e.ValueKind == JsonValueKind.String)
							.Select(static e => Enum.TryParse(e.GetString(), out ProblemType t) && Enum.IsDefined(t)
								? t
								: ProblemType.Unknown)
							.Where(static t => t != ProblemType.Unknown)
							.ToImmutableHashSet();
				}
				else
				{
					Log.Warning($"{AppPaths.SettingsFile} is not a JSON object. Using default settings.");
				}
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
		{
			Log.Warning($"Unable to read settings from {AppPaths.SettingsFile}: {e.Message}. Using default settings.");
		}

		settings._loading = false;
		Current = settings;

		return settings;
	}

	/// <summary>Writes settings to disk. Never throws.</summary>
	private void Save()
	{
		if (_loading) return;

		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.SettingsFile)!);
			using var buffer = new MemoryStream();
			using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
			{
				writer.WriteStartObject();
				writer.WriteString("logLevel", LogLevel.ToString());
				writer.WriteString("game", Game);
				if (GameVariant is { } gameVariant)
					writer.WriteString("gameVariant", gameVariant);
				else
					writer.WriteNull("gameVariant");

				if (GameInstallPath is { } installPath)
					writer.WriteString("gameInstallPath", installPath);
				else
					writer.WriteNull("gameInstallPath");

				writer.WriteStartArray("customInstalls");
				foreach (var install in CustomInstalls)
				{
					writer.WriteStartObject();
					writer.WriteString("game", install.Game);
					if (install.Variant is { } installVariant)
						writer.WriteString("variant", installVariant);
					else
						writer.WriteNull("variant");

					writer.WriteString("path", install.Path);
					writer.WriteEndObject();
				}

				writer.WriteEndArray();
				writer.WriteBoolean("checkForUpdates", CheckForUpdates);
				if (LastUpdateCheck is { } lastCheck)
					writer.WriteString("lastUpdateCheck", lastCheck.ToString("O"));
				else
					writer.WriteNull("lastUpdateCheck");

				if (LatestVersion is { } latest)
					writer.WriteString("latestVersion", latest);
				else
					writer.WriteNull("latestVersion");

				writer.WriteBoolean("downgraderKeepBackups", DowngraderKeepBackups);
				writer.WriteBoolean("downgraderDeleteDeltas", DowngraderDeleteDeltas);
				writer.WriteBoolean("scannerOverviewIssues", ScanOverviewIssues);
				writer.WriteBoolean("scannerWrongFormat", ScanWrongFormat);
				writer.WriteBoolean("scannerLoosePrevis", ScanLoosePrevis);
				writer.WriteBoolean("scannerJunkFiles", ScanJunkFiles);
				writer.WriteBoolean("scannerProblemOverrides", ScanProblemOverrides);
				writer.WriteBoolean("scannerRaceSubgraphs", ScanRaceSubgraphs);
				writer.WriteBoolean("scannerTextureIssues", ScanTextureIssues);
				writer.WriteBoolean("scannerMaterialIssues", ScanMaterialIssues);
				writer.WriteBoolean("scannerModuleIssues", ScanModuleIssues);
				writer.WriteBoolean("scannerBestPractices", ScanBestPractices);
				writer.WriteBoolean("scannerGameSettings", ScanGameSettings);
				writer.WriteBoolean("scannerModSettings", ScanModSettings);
				writer.WriteBoolean("scannerBadModFiles", ScanBadModFiles);
				writer.WriteBoolean("scannerReadArchives", ScanReadArchives);
				writer.WriteBoolean("scannerBaseGame", ScanBaseGame);
				writer.WriteBoolean("scannerDLC", ScanDLC);
				writer.WriteBoolean("scannerCC", ScanCC);
				writer.WriteStartArray("scannerDisabledProblems");
				foreach (var type in ScanDisabledProblems.OrderBy(static t => t.ToString(), StringComparer.Ordinal))
					writer.WriteStringValue(type.ToString());

				writer.WriteEndArray();
				writer.WriteStartArray("scannerDisabledJunk");
				foreach (var pattern in ScanDisabledJunk.OrderBy(static p => p, StringComparer.Ordinal))
					writer.WriteStringValue(pattern);

				writer.WriteEndArray();
				writer.WriteEndObject();
			}

			var json = Encoding.UTF8.GetString(buffer.ToArray());

			var temp = AppPaths.SettingsFile + ".tmp";
			File.WriteAllText(temp, json + Environment.NewLine);
			File.Move(temp, AppPaths.SettingsFile, true);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			Log.Warning($"Unable to save settings to {AppPaths.SettingsFile}: {e.Message}");
		}
	}

	private static bool TryReadEnum<T>(JsonElement root, string name, out T value) where T : struct, Enum
	{
		value = default;
		if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String) return false;

		if (Enum.TryParse(element.GetString(), true, out T parsed) && Enum.IsDefined(parsed))
		{
			value = parsed;
			return true;
		}

		Log.Warning($"Ignoring invalid value for '{name}': {element.GetString()}");
		return false;
	}

	private static bool TryReadBool(JsonElement root, string name, out bool value)
	{
		value = false;
		if (!root.TryGetProperty(name, out var element) ||
		    element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
			return false;

		value = element.GetBoolean();
		return true;
	}

	private static bool TryReadString(JsonElement root, string name, out string value)
	{
		value = "";
		if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String) return false;

		value = element.GetString() ?? "";
		return value.Length > 0;
	}

	private static bool TryReadDate(JsonElement root, string name, out DateTimeOffset value)
	{
		value = default;
		if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String) return false;

		if (DateTimeOffset.TryParse(element.GetString(), CultureInfo.InvariantCulture,
			    DateTimeStyles.RoundtripKind, out value))
			return true;

		Log.Warning($"Ignoring invalid value for '{name}': {element.GetString()}");
		return false;
	}
}

/// <summary>A manually-added install path, with the game and variant it was added for.</summary>
public sealed record CustomInstall(string Game, string? Variant, string Path)
{
	public bool Matches(string game, string path) =>
		Game.Equals(game, StringComparison.OrdinalIgnoreCase) && Path.Equals(path, StringComparison.OrdinalIgnoreCase);
}

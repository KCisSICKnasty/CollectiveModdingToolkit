using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CollectiveModdingToolkit.Managers;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public sealed class VariantDetectionTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "cmt-variant-" + Guid.NewGuid().ToString("N"));

	public VariantDetectionTests() => Directory.CreateDirectory(Path.Combine(_root, "Data"));

	public void Dispose() => Directory.Delete(_root, true);

	private static VariantDefinition LoadLondon() =>
		JsonSerializer.Deserialize(
			File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "Games", "variants",
				"fallout4-london.json")),
			AppJsonContext.Default.VariantDefinition)!;

	private string EmptyDlcList() => Path.Combine(_root, "DLCList.txt");

	// Detect() looks variants up in the catalog, which needs Avalonia's asset loader, so these tests use their own list.
	private VariantDetection Detect(FakeManager manager, string? dlcList = null) =>
		VariantDetector.Detect(GameProfileTests.LoadFallout4(), manager, [LoadLondon()], dlcList ?? EmptyDlcList());

	[Fact]
	public void LondonVariantLoads()
	{
		var london = LoadLondon();
		Assert.Equal("fallout4", london.Parent);
		Assert.Contains("LondonWorldSpace.esm", london.MarkerFiles!);

		var profile = new GameProfile(GameProfileTests.LoadFallout4(), london);
		Assert.Equal("Fallout4.esm", profile.AllMasters.First());
		Assert.Equal("LondonWorldSpace.esm", profile.AllMasters.Last());
		Assert.True(profile.IsBaseGameName("LondonWorldSpace - Textures12"));
		Assert.Contains(GameVersion.OldGen, profile.RequiredGameVersions);
	}

	[Fact]
	public void ManagerGameNameSelectsVariant()
	{
		var result = Detect(new FakeManager(_root) { GameName = "Fallout 4 London" });
		Assert.Equal("Fallout 4 London", result.Profile.Name);
		Assert.Equal(VariantSource.Manager, result.Source);
	}

	[Fact]
	public void DlcListEntrySelectsVariant()
	{
		File.WriteAllLines(EmptyDlcList(), ["DLCCoast.esm", "LondonWorldSpace.esm"]);
		var result = Detect(new FakeManager(_root));
		Assert.Equal(VariantSource.DlcList, result.Source);
		Assert.Equal("Fallout 4 London", result.Profile.Name);
	}

	[Fact]
	public void MarkerFileInTheManagersViewSelectsVariant()
	{
		File.WriteAllText(Path.Combine(_root, "Data", "LondonWorldSpace.esm"), "");
		var result = Detect(new FakeManager(_root));
		Assert.Equal(VariantSource.MarkerFile, result.Source);
		Assert.Equal("Fallout 4 London", result.Profile.Name);
	}

	[Fact]
	public void PlainFallout4StaysFallout4()
	{
		var result = Detect(new FakeManager(_root) { GameName = "Fallout 4" });
		Assert.Equal(VariantSource.None, result.Source);
		Assert.Equal("Fallout 4", result.Profile.Name);
		Assert.Null(result.Note);
	}

	[Fact]
	public void VariantIniDefaultsLayerOverBethini()
	{
		var game = GameProfileTests.LoadFallout4();
		var vanilla = new GameProfile(game);
		var london = new GameProfile(game, LoadLondon());

		Assert.Equal("800", GameSettingDefaults.Get(vanilla, "General", "iTextureDegradeDistance0")!.Default);
		var layered = GameSettingDefaults.Get(london, "General", "iTextureDegradeDistance0")!;
		Assert.Equal("1600", layered.Default);
		Assert.Equal("Fallout4.ini", layered.Ini);

		// A key Bethini doesn't know still gets a default.
		Assert.Null(GameSettingDefaults.Get(vanilla, "Interface", "fDefaultWorldFOV"));
		Assert.Equal("70", GameSettingDefaults.Get(london, "Interface", "fDefaultWorldFOV")!.Default);
	}

	[Fact]
	public void CatalogResolvesVariantsByName()
	{
		var (game, variant) = GameCatalog.Resolve("Fallout 4 London");
		Assert.Equal("fallout4", game.Id);
		Assert.Equal("fallout4-london", variant?.Id);
		Assert.Null(GameCatalog.Resolve("Fallout 4").Variant);
		Assert.Equal(["fallout4-london"], GameCatalog.VariantsOf(game).Select(static v => v.Id));
	}

	private sealed class FakeManager(string gamePath) : IModManager
	{
		public string AppName => "Fake";
		public string? AppPath => null;
		public Version? AppVersion => null;
		public string? AppVersionString => null;
		public string? GamePath { get; } = gamePath;
		public string? Profile => null;
		public string? GameName { get; init; }
		public string PluginsTxtPath => string.Empty;
		public string GameIniFolderPath => string.Empty;
		public IReadOnlyList<string> StagePaths => [];
		public IReadOnlyList<string> SkipFileSuffixes => [];
		public IReadOnlyList<string> SkipDirectories => [];

		public FileOrigin? Resolve(string path) =>
			File.Exists(path) ? new FileOrigin(FileOriginKind.GameFolder, path) : null;
	}
}

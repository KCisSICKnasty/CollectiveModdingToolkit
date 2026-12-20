using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public class GameProfileTests
{
	private static readonly string GamesFolder = Path.Combine(AppContext.BaseDirectory, "Assets", "Games");

	internal static GameDefinition LoadFallout4() =>
		JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(GamesFolder, "fallout4.json")),
			AppJsonContext.Default.GameDefinition)!;

	[Fact]
	public void Fallout4DefinitionLoads()
	{
		var game = LoadFallout4();
		Assert.Equal("Fallout 4", game.Name);
		Assert.Equal("Fallout4.exe", game.MainExe);
		Assert.Contains("Fallout4.esm", game.BaseMasters);
		Assert.Equal(7, game.DlcMasters.Count);
	}

	[Fact]
	public void EveryGameFileParses()
	{
		foreach (var file in Directory.EnumerateFiles(GamesFolder, "*.json", SearchOption.AllDirectories))
		{
			var json = File.ReadAllText(file);
			var isVariant = json.Contains("\"parent\"", StringComparison.Ordinal);
			Assert.True(isVariant
					? JsonSerializer.Deserialize(json, AppJsonContext.Default.VariantDefinition) != null
					: JsonSerializer.Deserialize(json, AppJsonContext.Default.GameDefinition) != null,
				file);
		}
	}

	[Fact]
	public void BaseAndDlcNamesAreClassifiedByStem()
	{
		var profile = new GameProfile(LoadFallout4());
		Assert.True(profile.IsBaseGameName("fallout4"));
		Assert.True(profile.IsBaseGameName("Fallout4.esm"));
		Assert.True(profile.IsDLCName("DLCCoast"));
		Assert.False(profile.IsBaseGameName("DLCCoast"));
		Assert.False(profile.IsDLCName("SomeMod"));
	}

	[Fact]
	public void VariantLayersOverItsParent()
	{
		var variant = new VariantDefinition("test", "Test Variant", "fallout4",
			["Fallout 4 Test"], AddedMasters: ["TestWorld.esm"]);
		var profile = new GameProfile(LoadFallout4(), variant);

		Assert.Equal("Test Variant", profile.Name);
		Assert.Equal("Fallout4.exe", profile.MainExe);
		Assert.Contains("Fallout 4 Test", profile.ManagerGameNames);
		Assert.Contains("Fallout 4", profile.ManagerGameNames);
		Assert.True(profile.IsBaseGameName("TestWorld - Textures1"));
		Assert.Equal("TestWorld.esm", profile.AllMasters.Last());
	}

	[Fact]
	public void VariantMustMatchItsParent() =>
		Assert.Throws<ArgumentException>(static () =>
			new GameProfile(LoadFallout4(), new VariantDefinition("x", "X", "skyrimse")));

	[Fact]
	public void FoundInstallsAreDistinctAndHaveTheExe()
	{
		var game = LoadFallout4();
		var installs = InstallFinder.Find(game);

		// Depends on the machine, but whatever is found must be real and listed once.
		Assert.All(installs, i => Assert.True(File.Exists(Path.Combine(i.Path, game.MainExe)), i.Path));
		Assert.Equal(installs.Count, installs.Select(i => i.Path.ToLowerInvariant()).Distinct().Count());
	}
}

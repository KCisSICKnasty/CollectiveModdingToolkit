using System.IO;
using CollectiveModdingToolkit.Models.Games;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

/// <summary>A test that needs Fallout4.esm from a local install, and is skipped where there isn't one (CI).</summary>
public sealed class RequiresFallout4Attribute : FactAttribute
{
	public RequiresFallout4Attribute()
	{
		var path = InstallFinder.FindPath(GameProfileTests.LoadFallout4());
		if (path == null || !File.Exists(Path.Combine(path, "Data", "Fallout4.esm")))
			Skip = "Fallout 4 isn't installed.";
	}
}

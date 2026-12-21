using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public class ModuleCheckerTests
{
	private const string Master = "Fallout4.esm";

	/// <summary>
	///     Runs the checker over a fixture plugin (built from Spriggit YAML) loaded after Fallout4.esm from the local install.
	/// </summary>
	private static List<ModuleIssue> CheckFixture(string fixtureName)
	{
		var masterPath = FindFallout4Master();
		var fixturePath = SpriggitFixtures.GetPlugin(fixtureName);
		var fileName = Path.GetFileName(fixturePath);

		var masterModule = new Module(Master, masterPath, null);
		var fixture = new Module(fileName, fixturePath, null);
		masterModule.ReadHeader();
		fixture.ReadHeader();

		var modules = new Dictionary<string, Module>(StringComparer.OrdinalIgnoreCase)
		{
			[Master] = masterModule,
			[fileName] = fixture,
		};

		using var context = ModuleCheckContext.Create([Master, fileName], modules, CancellationToken.None);
		return ModuleChecker.Check(context, fixture);
	}

	private static string FindFallout4Master()
	{
		var installPath = InstallFinder.FindPath(GameProfileTests.LoadFallout4());
		var masterPath = installPath == null
			? null
			: Path.Combine(installPath, "Data", Master);
		if (installPath == null || masterPath == null || !File.Exists(masterPath))
			throw new FileNotFoundException($"{Master} is required. Install Fallout 4 (found via the registry).");

		return masterPath;
	}

	[RequiresFallout4]
	public void WorkshopObjectTest_AllObjectsFlagged()
	{
		// EditorID of all objects is fixture_Control or fixture_N
		const string fixture = "WorkshopObjectTest";

		var issues = CheckFixture(fixture);
		Assert.NotEmpty(issues);

		var flagged = new List<string>();
		foreach (var issue in issues)
		{
			Assert.NotNull(issue.Items);
			Assert.NotEmpty(issue.Items);
			foreach (var item in issue.Items)
			{
				// Control has no known issues
				Assert.DoesNotContain($"{fixture}_Control", item);

				// FULL - Name is the expected ProblemType for the fixture object
				// 'WorkshopObjectTest_1 "ModuleInvalidWorkshopObject" [FURN:01000801]'
				Assert.Contains(issue.Type.ToString(), item);

				flagged.Add(item.Split().First());
			}
		}

		// Each broken object is expected to be flagged exactly once.
		Assert.Distinct(flagged);
	}
}

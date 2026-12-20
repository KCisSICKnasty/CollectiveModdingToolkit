using System;
using System.Linq;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.ViewModels;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public class ProblemToggleTests
{
	[Fact]
	public void EveryProblemTypeHasExactlyOneHome()
	{
		var toggled = new SettingsViewModel().AllProblemToggles.Select(static t => t.Type).ToList();

		Assert.Empty(toggled.GroupBy(static t => t).Where(static g => g.Count() > 1).Select(static g => g.Key));
		Assert.DoesNotContain(toggled, SettingsViewModel.NotToggleable.Contains);

		var missing = Enum.GetValues<ProblemType>()
			.Except(toggled)
			.Except(SettingsViewModel.NotToggleable)
			.ToList();
		Assert.True(missing.Count == 0,
			$"Add to a list in SettingsViewModel or to NotToggleable: {string.Join(", ", missing)}");
	}

	[Fact]
	public void EveryProblemTypeHasADescription()
	{
		// Unknown is the only type allowed to fall through to the generic default.
		var types = Enum.GetValues<ProblemType>().Where(t => t != ProblemType.Unknown).ToList();
		var fallback = ProblemInfo.Describe(ProblemType.Unknown);

		var missing = types.Where(t => ProblemInfo.Describe(t) == fallback).ToList();
		Assert.True(missing.Count == 0,
			$"Add a case to ProblemInfo.Describe for: {string.Join(", ", missing)}");

		var duplicated = types.GroupBy(ProblemInfo.Describe).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
		Assert.True(duplicated.Count == 0, $"Descriptions used more than once: {string.Join(", ", duplicated)}");
	}
}

using System;
using System.IO;
using System.Runtime.CompilerServices;
using CollectiveModdingToolkit.Services;

namespace CollectiveModdingToolkit.Tests;

internal static class TestAssets
{
	/// <summary>Serves avares://CollectiveModdingToolkit/Assets/... from the copies next to the test assembly.</summary>
	[ModuleInitializer]
	internal static void Init() =>
		AssetFiles.Opener = static uri => File.OpenRead(Path.Combine(AppContext.BaseDirectory,
			uri.AbsolutePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
}

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

/// <summary>
///     Builds plugin fixtures from Spriggit YAML in <c>Fixtures/&lt;PluginName&gt;/</c>.
///     To create or edit one: make the plugin in xEdit or the CK, then run
///     <c>Spriggit.CLI serialize -i Plugin.esp -o Fixtures/Plugin -g Fallout4 -p Spriggit.Yaml.Fallout4 -v 0.41.0</c>.
/// </summary>
internal static class SpriggitFixtures
{
	private const string CliVersion = "0.41.0";

	private const string CliUrl =
		$"https://github.com/Mutagen-Modding/Spriggit/releases/download/{CliVersion}/SpriggitCLI.zip";

	private static readonly ConcurrentDictionary<string, Lazy<string>> Built = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Lazy<string> Cli = new(EnsureCli);

	/// <summary>Path of the built plugin for the fixture folder <paramref name="name" />, e.g. "WorkshopObjectTest".</summary>
	public static string GetPlugin(string name) =>
		Built.GetOrAdd(name, static n => new Lazy<string>(() => Build(n))).Value;

	private static string Build(string name)
	{
		var source = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
		Assert.True(Directory.Exists(source), $"Missing fixture folder: {source}");

		var meta = JsonElement.Parse(File.ReadAllText(Path.Combine(source, "spriggit-meta.json")));
		var modKey = meta.GetProperty("ModKey").GetString()!;

		var output = Path.Combine(FindRepoRoot(), ".tools", "built");
		Directory.CreateDirectory(output);
		var plugin = Path.Combine(output, modKey);
		File.Delete(plugin);

		Run(Cli.Value, "deserialize",
			"-i", source, "-o", plugin,
			"-p", meta.GetProperty("PackageName").GetString()!,
			"-v", meta.GetProperty("Version").GetString()!);

		Assert.True(File.Exists(plugin), $"Spriggit did not produce {plugin}");
		return plugin;
	}

	private static string EnsureCli()
	{
		var dir = Path.Combine(FindRepoRoot(), ".tools", $"Spriggit-{CliVersion}");
		var exe = Path.Combine(dir, "Spriggit.CLI.exe");
		if (File.Exists(exe)) return exe;

		var zip = dir + ".zip";
		Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
		using (var response = new HttpClient().GetAsync(CliUrl, HttpCompletionOption.ResponseHeadersRead).GetAwaiter()
			       .GetResult())
		{
			response.EnsureSuccessStatusCode();
			using var file = File.Create(zip);
			response.Content.CopyTo(file, null, CancellationToken.None);
		}

		ZipFile.ExtractToDirectory(zip, dir, true);
		File.Delete(zip);
		return exe;
	}

	/// <summary>The repo root, found from this source file's compile-time path.</summary>
	private static string FindRepoRoot([CallerFilePath] string sourceFile = "")
	{
		for (var dir = new DirectoryInfo(Path.GetDirectoryName(sourceFile)!); dir != null; dir = dir.Parent)
			if (dir.GetFiles("*.sln").Length > 0)
				return dir.FullName;

		throw new DirectoryNotFoundException($"Could not find the repo root above {sourceFile}.");
	}

	private static void Run(string exe, params string[] args)
	{
		var info = new ProcessStartInfo(exe)
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
		};
		foreach (var a in args) info.ArgumentList.Add(a);

		using var process = Process.Start(info)!;
		var stdout = process.StandardOutput.ReadToEndAsync();
		var stderr = process.StandardError.ReadToEndAsync();
		process.WaitForExit();
		Assert.True(process.ExitCode == 0,
			$"Spriggit failed ({process.ExitCode}):{Environment.NewLine}{stdout.Result}{Environment.NewLine}{stderr.Result}");
	}
}

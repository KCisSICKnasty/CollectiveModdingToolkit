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
using System.Threading.Tasks;
using Avalonia;
using CollectiveModdingToolkit.Services;

namespace CollectiveModdingToolkit;

internal static class Program
{
	[STAThread]
	public static void Main(string[] args)
	{
		Log.Initialize(LogLevel.Info, AppInfo.VersionString);
		Log.Level = AppSettings.Load().LogLevel;

		AppDomain.CurrentDomain.UnhandledException +=
			static (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
		TaskScheduler.UnobservedTaskException += static (_, e) =>
		{
			Log.Error("Unobserved task exception", e.Exception);
			e.SetObserved();
		};

		BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
	}

	private static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}

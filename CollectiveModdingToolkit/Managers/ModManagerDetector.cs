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
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;

namespace CollectiveModdingToolkit.Managers;

/// <summary>Works out which mod manager (if any) launched this app.</summary>
public static class ModManagerDetector
{
	/// <summary>
	///     Debug builds only: the full path of a ModOrganizer.exe or Vortex.exe to act as if launched by, for running
	///     from the IDE.
	/// </summary>
	// ReSharper disable once UnusedMember.Local
	private const string DebugManagerVariable = "CMT_DEBUG_MANAGER";

	private static readonly Lazy<Func<GameProfile, string?, IModManager>> Factory = new(DetectFactory);

	/// <summary>
	///     Returns a new instance of the mod manager that launched this app, set up for <paramref name="profile" />.
	///     Parent processes are only inspected once and later calls reuse that info.
	/// </summary>
	public static IModManager Detect(GameProfile profile, string? installPath = null) =>
		Factory.Value(profile, installPath);

	private static Func<GameProfile, string?, IModManager> DetectFactory()
	{
#if DEBUG
		if (Environment.GetEnvironmentVariable(DebugManagerVariable) is { Length: > 0 } debugPath &&
		    IsSupportedManager(debugPath))
			return (profile, installPath) => FromExePath(debugPath, profile, installPath)!;
#endif

		Log.Debug("Detector: inspecting parent processes");
		var processHandle = Computer.CurrentProcess;
		var bufferSize = (uint)Marshal.SizeOf<PROCESS_BASIC_INFORMATION>();
		PROCESS_BASIC_INFORMATION pbi = new();
		Process? keepAlive = null;
		for (var i = 0; i < 4; i++)
		{
			uint returnLength = 0;
			var status = NtQueryInformationProcessWrapper.NtQueryInformationProcess(processHandle,
				PROCESSINFOCLASS.ProcessBasicInformation, ref pbi, bufferSize, ref returnLength);
			if (status != 0) break;

			Process? parent;
			try
			{
				parent = Process.GetProcessById(pbi.InheritedFromUniqueProcessId.ToInt32());
			}
			catch (ArgumentException)
			{
				break;
			}

			Log.Debug($"Detector: parent #{i} is {parent.ProcessName} (pid {parent.Id})");
			if (parent.ProcessName == "explorer") break;

			if (parent.ProcessName is "ModOrganizer" or "Vortex")
			{
				string? exePath;
				try
				{
					exePath = parent.MainModule?.FileName;
				}
				catch (Win32Exception e)
				{
					Log.Warning($"Unable to read the path of {parent.ProcessName}: {e.Message}");
					break;
				}

				Log.Debug($"Detector: manager exe is {exePath}");
				if (exePath != null && IsSupportedManager(exePath))
					return (profile, installPath) => FromExePath(exePath, profile, installPath, parent)!;
				break;
			}

			processHandle = parent.Handle;
			keepAlive = parent; // Its handle closes when the Process is finalized.
		}

		GC.KeepAlive(keepAlive);
		Log.Debug("Detector: no supported mod manager found");
		return (profile, installPath) => new Unmanaged(profile, installPath);
	}

	private static bool IsSupportedManager(string exePath) =>
		Path.GetFileNameWithoutExtension(exePath).ToLowerInvariant() is "modorganizer" or "vortex";

	private static IModManager? FromExePath(string exePath, GameProfile profile, string? installPath,
		Process? process = null) =>
		Path.GetFileNameWithoutExtension(exePath).ToLowerInvariant() switch
		{
			"modorganizer" => new ModOrganizer(exePath, profile, process),
			"vortex" => new Vortex(exePath, profile, installPath),
			_ => null,
		};
}

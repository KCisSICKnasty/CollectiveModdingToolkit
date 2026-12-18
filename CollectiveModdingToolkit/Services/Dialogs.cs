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
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Views;

namespace CollectiveModdingToolkit.Services;

public interface IClipboardService
{
	Task SetTextAsync(string text);

	/// <summary>Puts a file on the clipboard, so it pastes as an attachment. Returns false on failure.</summary>
	Task<bool> SetFileAsync(string fileName, byte[] content);
}

public interface IDialogService
{
	void ShowAbout(string title, string text);
	void ShowListWindow(string title, IReadOnlyList<string> lines, string? info);

	/// <summary>Opens a window showing a texture. It doesn't block the app, and any number can be open.</summary>
	void ShowTexture(TextureSource source);

	/// <summary>Asks for a material file to open. Null if canceled.</summary>
	Task<string?> PickMaterialToOpenAsync(string? folder);

	/// <summary>Asks for a texture file. Null if canceled.</summary>
	Task<string?> PickTextureAsync(string? folder);

	/// <summary>Asks for a material file to point at. Null if canceled.</summary>
	Task<string?> PickMaterialAsync(string? folder);

	/// <summary>Asks where to save a material. Null if canceled.</summary>
	Task<string?> PickMaterialToSaveAsync(string suggestedName, string? folder);

	/// <summary>Asks where to save an HTML report. Null if canceled.</summary>
	Task<string?> PickHtmlToSaveAsync(string suggestedName);

	/// <summary>Asks for a folder. Null if canceled.</summary>
	Task<string?> PickFolderAsync(string title, string? folder);
}

/// <summary>Finds the app's main window without anything holding a static reference to it.</summary>
internal static class AppWindow
{
	public static Window? Main =>
		(Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
}

public sealed class ClipboardService : IClipboardService
{
	public async Task SetTextAsync(string text)
	{
		if (AppWindow.Main?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
	}

	public async Task<bool> SetFileAsync(string fileName, byte[] content)
	{
		if (AppWindow.Main is not { Clipboard: { } clipboard } window) return false;

		try
		{
			Directory.CreateDirectory(AppPaths.TempFolder);
			var path = Path.Combine(AppPaths.TempFolder, fileName);
			await File.WriteAllBytesAsync(path, content);

			if (await window.StorageProvider.TryGetFileFromPathAsync(path) is not { } file) return false;

			var item = DataTransferItem.CreateFile(file);
			var data = new DataTransfer();
			data.Add(item);
			await clipboard.SetDataAsync(data);
			return true;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			Log.Error("Clipboard: could not copy file", e);
			return false;
		}
	}
}

public sealed class DialogService : IDialogService
{
	private static readonly FilePickerFileType MaterialFiles = new("Materials (BGSM, BGEM, JSON)")
	{
		Patterns = ["*.bgsm", "*.bgem", "*.json"],
	};

	public void ShowAbout(string title, string text) => AboutWindow.Open(AppWindow.Main, title, text);

	public void ShowListWindow(string title, IReadOnlyList<string> lines, string? info) =>
		ListWindow.Open(AppWindow.Main, title, lines, info);

	public void ShowTexture(TextureSource source) => TextureViewerWindow.Open(AppWindow.Main, source);

	public async Task<string?> PickMaterialToOpenAsync(string? folder)
	{
		if (AppWindow.Main?.StorageProvider is not { CanOpen: true } storage) return null;

		var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Open Material",
			AllowMultiple = false,
			FileTypeFilter = [MaterialFiles],
			SuggestedStartLocation = await Folder(storage, folder),
		});
		return files.Count > 0 ? files[0].TryGetLocalPath() : null;
	}

	public async Task<string?> PickMaterialAsync(string? folder)
	{
		if (AppWindow.Main?.StorageProvider is not { CanOpen: true } storage) return null;

		var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Choose Material",
			AllowMultiple = false,
			FileTypeFilter = [new FilePickerFileType("Materials (BGSM, BGEM)") { Patterns = ["*.bgsm", "*.bgem"] }],
			SuggestedStartLocation = await Folder(storage, folder),
		});
		return files.Count > 0 ? files[0].TryGetLocalPath() : null;
	}

	public async Task<string?> PickTextureAsync(string? folder)
	{
		if (AppWindow.Main?.StorageProvider is not { CanOpen: true } storage) return null;

		var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Choose Texture",
			AllowMultiple = false,
			FileTypeFilter = [new FilePickerFileType("Textures (DDS)") { Patterns = ["*.dds"] }],
			SuggestedStartLocation = await Folder(storage, folder),
		});
		return files.Count > 0 ? files[0].TryGetLocalPath() : null;
	}

	public async Task<string?> PickMaterialToSaveAsync(string suggestedName, string? folder)
	{
		if (AppWindow.Main?.StorageProvider is not { CanSave: true } storage) return null;

		var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
		{
			Title = "Save Material",
			SuggestedFileName = suggestedName,
			FileTypeChoices = [MaterialFiles],
			SuggestedStartLocation = await Folder(storage, folder),
		});
		return file?.TryGetLocalPath();
	}

	public async Task<string?> PickHtmlToSaveAsync(string suggestedName)
	{
		if (AppWindow.Main?.StorageProvider is not { CanSave: true } storage) return null;

		var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
		{
			Title = "Export Scan Results",
			SuggestedFileName = suggestedName,
			DefaultExtension = "html",
			FileTypeChoices = [new FilePickerFileType("HTML page") { Patterns = ["*.html"] }],
		});
		return file?.TryGetLocalPath();
	}

	public async Task<string?> PickFolderAsync(string title, string? folder)
	{
		if (AppWindow.Main?.StorageProvider is not { CanPickFolder: true } storage) return null;

		var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
		{
			Title = title,
			AllowMultiple = false,
			SuggestedStartLocation = await Folder(storage, folder),
		});
		return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
	}

	private static async Task<IStorageFolder?> Folder(IStorageProvider storage, string? path) =>
		path == null ? null : await storage.TryGetFolderFromPathAsync(path);
}

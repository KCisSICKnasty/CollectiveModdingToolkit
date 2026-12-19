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

using System.Threading.Tasks;
using Avalonia.Controls;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CollectiveModdingToolkit.ViewModels;

/// <summary>Composes the window: owns the shared session and one view model per tab.</summary>
public sealed partial class MainWindowViewModel : ViewModelBase
{
	private const int ScriptExtenderTabIndex = 2;
	private const int ArchivesTabIndex = 3;
	private const int DowngraderTabIndex = 5;
	private const int SettingsTabIndex = 7;

	/// <summary>Index of the Materials tab in the window's tab strip.</summary>
	private const int MaterialsTabIndex = 4;

	private readonly IClipboardService _clipboard;

	/// <summary>Also used by the XAML previewer.</summary>
	public MainWindowViewModel() : this(new ShellService(), new ClipboardService(), new DialogService())
	{
	}

	public MainWindowViewModel(IShellService shell, IClipboardService clipboard, IDialogService dialogs)
	{
		_clipboard = clipboard;
		Session = new GameSession();
		Update = new UpdateViewModel(shell);
		Overview = new OverviewViewModel(Session, shell);
		F4SE = new F4SEViewModel(Session, shell);
		Archives = new ArchivesViewModel(Session, shell, dialogs);
		Materials = new MaterialsViewModel(Session, shell, dialogs);
		Scanner = new TabScannerViewModel(Session, shell, clipboard, dialogs, EditMaterial);
		Downgrader = new DowngraderViewModel(Session, shell, dialogs);
		Tools = new ToolsViewModel(shell, clipboard);
		Settings = new SettingsViewModel(shell, Update, Session, dialogs);
		Session.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName is nameof(GameSession.Game) or nameof(GameSession.NoInstall)) OnGameChanged();
		};
		About = new AboutViewModel(shell, clipboard);
	}

	public GameSession Session { get; }

	// Tabs for things the loaded game doesn't have are hidden. Until a game loads, everything shows.
	public bool ShowScriptExtenderTab => HasInstall && Supports(GameFeature.ScriptExtender);
	public bool ShowArchivesTab => HasInstall && Supports(GameFeature.Ba2);
	public bool ShowMaterialsTab => HasInstall && Supports(GameFeature.Materials);
	public bool ShowDowngraderTab => HasInstall && Supports(GameFeature.Downgrader);

	/// <summary>False once loading finds no install, leaving only the Settings tab to fix that.</summary>
	public bool HasInstall => !Session.NoInstall;

	/// <summary>The selected tab, so other tabs can send the user somewhere.</summary>
	[ObservableProperty]
	public partial int SelectedTab { get; set; }

	public OverviewViewModel Overview { get; }
	public F4SEViewModel F4SE { get; }
	public ArchivesViewModel Archives { get; }
	public MaterialsViewModel Materials { get; }
	public TabScannerViewModel Scanner { get; }
	public DowngraderViewModel Downgrader { get; }
	public ToolsViewModel Tools { get; }
	public SettingsViewModel Settings { get; }
	public AboutViewModel About { get; }
	public UpdateViewModel Update { get; }

	/// <summary>Why the window can't close right now, or null if nothing is running.</summary>
	public string? BusyMessage =>
		Downgrader.IsBusy
			? "The Downgrader is patching game files. Wait for it to finish or press Cancel on the Downgrader tab before closing."
			: !Archives.IsNotProcessing
				? "The Archive Patcher is patching archives. Wait for it to finish before closing."
				: null;

	public static ErrorReporter Errors => ErrorReporter.Current;

	public string WindowTitle =>
		Session.Game is { } game ? $"{AppInfo.WindowTitle} ({game.Profile.Name})" : AppInfo.WindowTitle;

	private bool Supports(string feature) => Session.Game?.Profile.Has(feature) ?? true;

	private void OnGameChanged()
	{
		OnPropertyChanged(nameof(WindowTitle));
		OnPropertyChanged(nameof(HasInstall));
		OnPropertyChanged(nameof(ShowScriptExtenderTab));
		OnPropertyChanged(nameof(ShowArchivesTab));
		OnPropertyChanged(nameof(ShowMaterialsTab));
		OnPropertyChanged(nameof(ShowDowngraderTab));

		if (!HasInstall)
		{
			SelectedTab = SettingsTabIndex;
			return;
		}

		// Don't leave a tab that just vanished selected.
		var hidden = SelectedTab switch
		{
			ScriptExtenderTabIndex => !ShowScriptExtenderTab,
			ArchivesTabIndex => !ShowArchivesTab,
			MaterialsTabIndex => !ShowMaterialsTab,
			DowngraderTabIndex => !ShowDowngraderTab,
			_ => false,
		};
		if (hidden) SelectedTab = 0;
	}

	[RelayCommand]
	private Task CopyErrorAsync() => _clipboard.SetTextAsync(Errors.Message);

	private void EditMaterial(string path)
	{
		if (Materials.TryOpen(path)) SelectedTab = MaterialsTabIndex;
	}

	/// <summary>
	///     Loads the game and hardware info and checks for updates in the background. Call once the window is showing.
	/// </summary>
	public Task InitializeAsync() =>
		// The XAML previewer instantiates this via Design.DataContext; skip game scanning, hardware probing, and
		// update checks there.
		Design.IsDesignMode
			? Task.CompletedTask
			: Task.WhenAll(Session.LoadAsync(), Update.CheckOnLaunchAsync());
}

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
using System.Linq;
using System.Threading;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.FileTypes;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Fallout4;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Aspects;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Plugins.Records;
using static CollectiveModdingToolkit.Utilities;

namespace CollectiveModdingToolkit.Services;

/// <summary>One problem found with a module.</summary>
/// <param name="Items">Individual records the problem applies to, if it lists any.</param>
public readonly record struct ModuleIssue(
	ProblemType Type,
	Severity Severity,
	string Summary,
	string? Solution = null,
	IReadOnlyList<string>? Items = null
);

/// <summary>
///     Modules of a game opened with Mutagen.
/// </summary>
public sealed class ModuleCheckContext : IDisposable
{
	private readonly Dictionary<FormKey, string?> _editorIds = [];
	private readonly List<IFallout4ModGetter> _loaded = [];
	private readonly Dictionary<string, IFallout4ModGetter> _mods = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, int> _order = new(StringComparer.OrdinalIgnoreCase);
	private Dictionary<string, (int Index, bool IsLight)>? _slots;

	private ModuleCheckContext(IReadOnlyDictionary<string, Module> modules)
	{
		Modules = modules;
		LinkCache = null!;
	}

	/// <summary>Every installed module by name, enabled or not.</summary>
	public IReadOnlyDictionary<string, Module> Modules { get; }

	private ILinkCache LinkCache { get; set; }

	/// <summary>Modules that could not be opened, by module name.</summary>
	public Dictionary<string, string> LoadErrors { get; } = new(StringComparer.OrdinalIgnoreCase);

	public void Dispose()
	{
		foreach (var mod in _loaded) (mod as IDisposable)?.Dispose();
		_loaded.Clear();
		_mods.Clear();
	}

	public static ModuleCheckContext Create(Game game, CancellationToken token) =>
		Create(game.ModulesLoadOrder, game.ModulesWinning, token);

	public static ModuleCheckContext Create(IReadOnlyList<string> loadOrder,
		IReadOnlyDictionary<string, Module> modules, CancellationToken token)
	{
		var context = new ModuleCheckContext(modules);

		for (var i = 0; i < loadOrder.Count; i++) context._order[loadOrder[i]] = i;

		foreach (var name in loadOrder)
		{
			token.ThrowIfCancellationRequested();
			if (!modules.TryGetValue(name, out var module) || module.IsReadable != true) continue;

			try
			{
				var mod = Fallout4Mod.CreateFromBinaryOverlay(ModPath.FromPath(module.RealPath),
					Fallout4Release.Fallout4);
				context._loaded.Add(mod);
				context._mods[name] = mod;
			}
			catch (Exception e) when (e is not OperationCanceledException)
			{
				Log.Error($"ModuleChecker: could not open {name}", e);
				context.LoadErrors[name] = $"{e.GetType().Name}: {e.Message}";
			}
		}

		context.LinkCache = context._loaded.ToImmutableLinkCache<IFallout4Mod, IFallout4ModGetter>();
		return context;
	}

	public bool TryGetMod(string name, out IFallout4ModGetter mod) => _mods.TryGetValue(name, out mod!);

	/// <summary>Position in the load order the game actually uses. Master-flagged modules load first.</summary>
	public (int Group, int Index)? GetEffectiveOrder(string name)
	{
		if (!_order.TryGetValue(name, out var index)) return null;

		var isMaster = _mods.TryGetValue(name, out var mod) &&
		               mod.ModHeader.Flags.HasFlag(Fallout4ModHeader.HeaderFlag.Master);
		return (isMaster ? 0 : 1, index);
	}

	/// <summary>
	///     Load order-adjusted form ID. Null if the module is not enabled.
	/// </summary>
	public uint? GetLoadOrderFormId(FormKey formKey)
	{
		_slots ??= BuildSlots();
		if (!_slots.TryGetValue(formKey.ModKey.FileName.String, out var slot)) return null;
		return slot.IsLight
			? 0xFE000000u | ((uint)slot.Index << 12) | (formKey.ID & 0xFFFu)
			: ((uint)slot.Index << 24) | formKey.ID;
	}

	private Dictionary<string, (int Index, bool IsLight)> BuildSlots()
	{
		var slots = new Dictionary<string, (int, bool)>(StringComparer.OrdinalIgnoreCase);
		int full = 0, light = 0;

		foreach (var name in _order.Keys.OrderBy(GetEffectiveOrder))
		{
			var isLight = _mods.TryGetValue(name, out var mod) &&
			              mod.ModHeader.Flags.HasFlag(Fallout4ModHeader.HeaderFlag.Small);
			slots[name] = isLight ? (light++, true) : (full++, false);
		}

		return slots;
	}

	/// <summary>EditorID of a record, cached because the same few records are resolved thousands of times.</summary>
	public string? GetEditorId<T>(IFormLinkGetter<T> link) where T : class, IFallout4MajorRecordGetter
	{
		if (link.IsNull) return null;
		if (_editorIds.TryGetValue(link.FormKey, out var cached)) return cached;

		var editorId = link.TryResolve(LinkCache, out var record) ? record.EditorID : null;
		_editorIds[link.FormKey] = editorId;
		return editorId;
	}
}

public static class ModuleChecker
{
	/// <summary>Problems that may crash the game or break functionality.</summary>
	private const Severity Error = Severity.Medium;

	/// <summary>Problems that work but are suboptimal or confusing.</summary>
	private const Severity Warning = Severity.Low;

	private const string ReportSolution = "[accent]Report it[/accent] to the mod author.";

	private const string ResaveSolution =
		ReportSolution +
		" [accent]Resaving the file[/accent] with [accent]Creation Kit[/accent] [i]might[/i] repair it.";

	private const string InvalidWorkshopObjectSummary =
		"This module adds workshop objects which are [warning]not properly set up[/warning], and [bad]will not function as intended[/bad].";

	/// <summary>Editor IDs of workshop rating actor values, beyond those starting with "WorkshopRating".</summary>
	private static readonly HashSet<string> WorkshopActorValues =
	[
		with(StringComparer.OrdinalIgnoreCase),
		"WorkshopFastTravel",
		"WorkshopHideHappinessBarAV",
		"WorkshopPlacementAllowWaterAV",
		"WorkshopPlacementRestrictToDirtAV",
		"WorkshopPlacementRestrictToWaterAV",
		"WorkshopResourceObject",
		"DLC01WorkshopResourceTargetActive",
		"DLC02WorkshopCheering",
		"DLC02WorkshopWork24HoursFlag",
		"DLC06WorkshopItemWantsAcousticSpaceAV",
		"DLC06WorkshopReadyToKill",
		"DLC04WorkshopRaiderGangValue",
	];

	private static readonly WorkshopObjectRule[] WorkshopRules =
	[
		new(ProblemType.ModuleInvalidWorkshopObject,
			"These objects have [bad]no scripts attached[/bad].",
			static o => o.Scripts is not { Count: > 0 }),

		new(ProblemType.ModuleInvalidWorkshopObject,
			"These objects [bad]do not use WorkshopObjectScript[/bad].",
			static o => o is { Scripts: { Count: > 0 }, ObjectScript: null }),

		new(ProblemType.ModuleInvalidWorkshopObject,
			"These objects' [accent]WorkshopObjectScript[/accent] [bad]do not link the WorkshopParent quest[/bad].",
			static o => o.ObjectScript is { } script &&
			            script.Properties.FirstOrDefault(static p =>
				            SameText(p.Name, "WorkshopParent")) is not IScriptObjectPropertyGetter
			            {
				            Object.IsNull: false,
			            }),
	];

	/// <summary>Checks a module whose header was read successfully.</summary>
	public static List<ModuleIssue> Check(ModuleCheckContext context, Module module)
	{
		List<ModuleIssue> issues = [];

		if (context.LoadErrors.TryGetValue(module.Name, out var error))
		{
			issues.Add(new ModuleIssue(ProblemType.InvalidModule, Severity.Critical,
				$"This module could not be parsed. The cause is an unexpected format or corruption.\n{error}",
				ResaveSolution));
			return issues;
		}

		if (!context.TryGetMod(module.Name, out var mod)) return issues;

		CheckMasters(issues, context, module, mod);
		CheckWorkshopObjects(issues, context, mod);

		return issues;
	}

	private static void CheckMasters(List<ModuleIssue> issues, ModuleCheckContext context, Module module,
		IFallout4ModGetter mod)
	{
		var ownOrder = context.GetEffectiveOrder(module.Name);

		foreach (var masterRef in mod.MasterReferences)
		{
			var masterName = masterRef.Master.FileName.String;

			if (!context.Modules.ContainsKey(masterName))
			{
				issues.Add(new ModuleIssue(ProblemType.ModuleMissingMaster, Error,
					$"This module's master [accent]{masterName}[/accent] is [bad]not installed[/bad].",
					"Install the missing master, or [accent]disable[/accent] this module."));
				continue;
			}

			if (context.GetEffectiveOrder(masterName) is not { } masterOrder)
			{
				issues.Add(new ModuleIssue(ProblemType.ModuleMissingMaster, Error,
					$"This module's master [accent]{masterName}[/accent] is installed but [bad]not enabled[/bad].",
					"Enable the master, or [accent]disable[/accent] this module."));
				continue;
			}

			if (ownOrder is { } own && masterOrder.CompareTo(own) > 0)
				issues.Add(new ModuleIssue(ProblemType.ModuleMissingMaster, Error,
					$"This module's master [accent]{masterName}[/accent] [bad]loads after it[/bad].",
					"Move the master above this module in the load order."));
		}
	}

	private static bool HasWorkshopProperty(ModuleCheckContext context,
		IReadOnlyList<IObjectPropertyGetter>? properties)
	{
		if (properties == null) return false;

		foreach (var property in properties)
			if (context.GetEditorId(property.ActorValue) is { } editorId &&
			    (editorId.Contains("WorkshopRating", StringComparison.OrdinalIgnoreCase) ||
			     WorkshopActorValues.Contains(editorId)))
				return true;

		return false;
	}

	private static void CheckWorkshopObjects(List<ModuleIssue> issues, ModuleCheckContext context,
		IFallout4ModGetter mod)
	{
		// Tested with WorkshopRatingDamageSafety
		// Worked: Activator, Container, Flora, Furniture, Movable Static, NPC, Terminal
		// Failed: Light, Door (can't have properties)

		var modKey = mod.ModKey;
		var found = new List<string>?[WorkshopRules.Length];

		foreach (var r in mod.Activators) CheckObject(r);
		foreach (var r in mod.Containers) CheckObject(r);
		foreach (var r in mod.Florae) CheckObject(r);
		foreach (var r in mod.Furniture) CheckObject(r);
		foreach (var r in mod.MovableStatics) CheckObject(r);
		foreach (var r in mod.Npcs) CheckObject(r);
		foreach (var r in mod.Terminals) CheckObject(r);

		for (var i = 0; i < WorkshopRules.Length; i++)
			if (found[i] is { Count: > 0 } items)
				issues.Add(new ModuleIssue(WorkshopRules[i].Type,
					Error,
					string.Join(Environment.NewLine, InvalidWorkshopObjectSummary, WorkshopRules[i].Description),
					ReportSolution,
					items));

		return;

		void CheckObject(IMajorRecordGetter record)
		{
			if (ToWorkshopObject(record) is not { } workshopObject ||
			    !HasWorkshopProperty(context, workshopObject.Properties)) return;

			var isOverride = record.FormKey.ModKey != modKey;

			for (var i = 0; i < WorkshopRules.Length; i++)
				if (WorkshopRules[i].IsBroken(workshopObject))
					(found[i] ??= []).Add(Describe(context, record, isOverride));
		}
	}

	private static WorkshopObject? ToWorkshopObject(IMajorRecordGetter record) => record switch
	{
		IActivatorGetter r => WorkshopObject.From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
		IContainerGetter r => WorkshopObject.From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
		IFloraGetter r => WorkshopObject.From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
		IFurnitureGetter r => WorkshopObject.From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
		IMovableStaticGetter r => WorkshopObject.From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
		INpcGetter r => WorkshopObject.From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
		ITerminalGetter r => WorkshopObject.From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
		_ => null,
	};

	private static string Describe(ModuleCheckContext context, IMajorRecordGetter record, bool isOverride)
	{
		var editorId = record.EditorID == null ? string.Empty : $"{record.EditorID} ";
		var name = (record as INamedGetter)?.Name is { Length: > 0 } n ? $"\"{n}\" " : string.Empty;
		var formId = context.GetLoadOrderFormId(record.FormKey) is { } id
			? id.ToString("X8")
			: record.FormKey.ID.ToString("X6");
		var signature = GetRecordSignature(record);
		return
			$"{editorId}{name}[{signature}:{formId}]{(isOverride ? $" (override of {record.FormKey.ModKey.FileName})" : string.Empty)}";
	}

	/// <summary>A workshop object to be checked against rules.</summary>
	private readonly record struct WorkshopObject(
		IMajorRecordGetter Record,
		IReadOnlyList<IObjectPropertyGetter>? Properties,
		IReadOnlyList<IScriptEntryGetter>? Scripts,
		IScriptEntryGetter? ObjectScript)
	{
		public static WorkshopObject From(IMajorRecordGetter record,
			IReadOnlyList<IObjectPropertyGetter>? properties, IReadOnlyList<IScriptEntryGetter>? scripts) =>
			new(record, properties, scripts,
				scripts?.FirstOrDefault(static scr => SameText(scr.Name, "WorkshopObjectScript")));
	}

	/// <summary>One way a workshop object can be set up wrong.</summary>
	private sealed record WorkshopObjectRule(
		ProblemType Type,
		string Description,
		Func<WorkshopObject, bool> IsBroken);
}

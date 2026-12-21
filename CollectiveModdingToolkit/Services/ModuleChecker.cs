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

	/// <summary>Resolves a link to an NPC. Fails for unresolvable links and non-NPC targets, such as leveled NPCs.</summary>
	public bool TryResolveNpc(IFormLinkGetter link, out INpcGetter npc)
	{
		npc = null!;
		return !link.IsNull && link.TryResolve(LinkCache, out npc!);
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

	private const string InvalidWorkshopObjectDetail =
		"These objects have [bad]no script linking the WorkshopParent quest[/bad].";

	/// <summary>Editor IDs of workshop rating actor values, beyond those containing "WorkshopRating".</summary>
	private static readonly HashSet<string> WorkshopActorValues =
	[
		with(StringComparer.OrdinalIgnoreCase),
		"Safety", // "Defense" [AVIF:00000333]
		"Beds", // [AVIF:00000334]
		"Water", // [AVIF:00000332]
		"PowerGenerated", // [AVIF:0000032E]
		"PowerRadiation", // [AVIF:0000032F]
		// "PowerRequired", // [AVIF:00000330]
		"vendorIncome", // "Vendor Income" [AVIF:0010C847]
	];

	/// <summary>Editor IDs of WorkshopRating actor values to ignore.</summary>
	private static readonly HashSet<string> WorkshopActorValuesIgnore =
	[
		with(StringComparer.OrdinalIgnoreCase),
		"WorkshopRatingPopulation", // [AVIF:0012723E]
		"WorkshopRatingPopulationRobots", // [AVIF:0012723F]
	];

	/// <summary>"Workshop Parent Quest" [QUST:0002058E], which every workshop script must link.</summary>
	private static readonly FormKey WorkshopParentQuest = FormKey.Factory("02058E:Fallout4.esm");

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
		{
			if (context.GetEditorId(property.ActorValue) is not { } editorId) continue;
			if (WorkshopActorValuesIgnore.Contains(editorId)) continue;

			if (WorkshopActorValues.Contains(editorId) ||
			    editorId.Contains("WorkshopRating", StringComparison.OrdinalIgnoreCase))
				return true;
		}

		return false;
	}

	private static void CheckWorkshopObjects(List<ModuleIssue> issues, ModuleCheckContext context,
		IFallout4ModGetter mod)
	{
		// Tested with WorkshopRatingDamageSafety
		// Worked: Activator, Container, Flora, Furniture, Movable Static, NPC, Terminal
		// Failed: Light, Door (can't have properties)

		var modKey = mod.ModKey;
		var found = new List<string>();

		foreach (var r in mod.Activators) CheckObject(r);
		foreach (var r in mod.Containers) CheckObject(r);
		foreach (var r in mod.Florae) CheckObject(r);
		foreach (var r in mod.Furniture) CheckObject(r);
		foreach (var r in mod.MovableStatics) CheckObject(r);
		foreach (var r in mod.Npcs) CheckObject(r);
		foreach (var r in mod.Terminals) CheckObject(r);

		if (found.Count > 0)
			issues.Add(new ModuleIssue(ProblemType.ModuleInvalidWorkshopObject,
				Error,
				string.Join(Environment.NewLine,
					$"This module adds [warning]{found.Count}[/warning] workshop objects which are [warning]not properly set up[/warning], and [bad]will not function as intended[/bad].",
					InvalidWorkshopObjectDetail), ReportSolution, found));

		return;

		void CheckObject(IMajorRecordGetter record)
		{
			if (ToWorkshopObject(context, record) is not { } workshopObject ||
			    !HasWorkshopProperty(context, workshopObject.Properties) ||
			    workshopObject.ScriptUnverifiable) return;

			if (workshopObject.Scripts.Count == 0 || !workshopObject.Scripts.Any(LinksWorkshopParent))
				found.Add(Describe(context, record, record.FormKey.ModKey != modKey));
		}
	}

	/// <summary>Whether any property of the script, whatever its name, points at the WorkshopParent quest.</summary>
	private static bool LinksWorkshopParent(IScriptEntryGetter script) =>
		script.Properties.Any(static p =>
			p is IScriptObjectPropertyGetter { Object.FormKey: var quest } && quest == WorkshopParentQuest);

	private static WorkshopObject? ToWorkshopObject(ModuleCheckContext context, IMajorRecordGetter record) =>
		record switch
		{
			IActivatorGetter r => From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
			IContainerGetter r => From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
			IFloraGetter r => From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
			IFurnitureGetter r => From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
			IMovableStaticGetter r => From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
			ITerminalGetter r => From(r, r.Properties, r.VirtualMachineAdapter?.Scripts),
			INpcGetter r => FromNpc(context, r),
			_ => null,
		};

	private static WorkshopObject From(IMajorRecordGetter record, IReadOnlyList<IObjectPropertyGetter>? properties,
		IReadOnlyList<IScriptEntryGetter>? scripts) =>
		new(record, properties, scripts ?? [], false);

	/// <summary>
	///     Gathers an NPC's scripts, including those inherited through its chain of script templates.
	///     Unresolvable templates (missing or leveled) are marked unverifiable to avoid false positives.
	/// </summary>
	private static WorkshopObject FromNpc(ModuleCheckContext context, INpcGetter npc)
	{
		List<IScriptEntryGetter> scripts = [];
		HashSet<FormKey> visited = [];
		var unverifiable = false;
		var current = npc;

		while (visited.Add(current.FormKey))
		{
			if (current.VirtualMachineAdapter?.Scripts is { } own) scripts.AddRange(own);

			if (!current.UseTemplateActors.HasFlag(Npc.TemplateActorType.Script) ||
			    current.TemplateActors is not { ScriptTemplate.IsNull: false } actors)
				break;

			if (!context.TryResolveNpc(actors.ScriptTemplate, out var template))
			{
				unverifiable = true;
				break;
			}

			current = template;
		}

		return new WorkshopObject(npc, npc.Properties, scripts, unverifiable);
	}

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
	/// <param name="Scripts">Every script that applies, including those an NPC inherits from script templates.</param>
	/// <param name="ScriptUnverifiable">An NPC's script template chain could not be followed.</param>
	private readonly record struct WorkshopObject(
		IMajorRecordGetter Record,
		IReadOnlyList<IObjectPropertyGetter>? Properties,
		IReadOnlyList<IScriptEntryGetter> Scripts,
		bool ScriptUnverifiable);

	/// <summary>One way a workshop object can be set up wrong.</summary>
	private sealed record WorkshopObjectRule(
		ProblemType Type,
		string Description,
		Func<WorkshopObject, bool> IsBroken);
}

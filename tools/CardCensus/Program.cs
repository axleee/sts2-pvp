// Card census: classifies every native card by what the duel must support
// before the card can resolve completely through the native play path.
//
// Usage: CardCensus <sts2.dll> <card-coverage.json> <out.json> <out.md>
//
// Reads metadata and IL only (System.Reflection.Metadata); game code is never
// loaded or executed. The admission criteria mirror
// Mod/NativeCardAdmission.NativePlayGaps; keep the two in sync.
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

const string CardNs = "MegaCrit.Sts2.Core.Models.Cards";
const string PowerNs = "MegaCrit.Sts2.Core.Models.Powers";

// Powers the native planning snapshot carries back into the duel
// (Mod/NativePlanningSnapshot.cs). Anything else is unmodeled.
var modeledPowers = new HashSet<string>(StringComparer.Ordinal)
{
    "StrengthPower", "DexterityPower", "WeakPower", "VulnerablePower", "PoisonPower", "DoomPower",
    "BufferPower", "IntangiblePower", "ThornsPower", "FocusPower", "AimPower", "MasterPlannerPower", "VigorPower",
    "DebilitatePower", "HangPower", "ShrinkPower"
};

if (args.Length != 4)
{
    Console.Error.WriteLine("Usage: CardCensus <sts2.dll> <card-coverage.json> <out.json> <out.md>");
    return 2;
}

var coverage = JsonDocument.Parse(File.ReadAllText(args[1])).RootElement.EnumerateArray()
    .ToDictionary(card => card.GetProperty("nativeType").GetString()!, card => card);

using var pe = new PEReader(File.OpenRead(args[0]));
var md = pe.GetMetadataReader();
var sig = new SignatureNames();
var opcodes = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode))
    .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(code => (ushort)code.Value);

var types = md.TypeDefinitions.Select(handle => (handle, def: md.GetTypeDefinition(handle))).ToArray();
string Ns(TypeDefinition def) => md.GetString(def.Namespace);
string Name(TypeDefinition def) => md.GetString(def.Name);

// Overridden hook methods declared directly on a type (virtual, not a new slot),
// excluding getters and the play/upgrade entry points.
string[] Hooks(TypeDefinition def) => def.GetMethods().Select(md.GetMethodDefinition)
    .Where(m => (m.Attributes & MethodAttributes.Virtual) != 0 && (m.Attributes & MethodAttributes.NewSlot) == 0)
    .Select(m => md.GetString(m.Name))
    .Where(n => !n.StartsWith("get_", StringComparison.Ordinal) && n is not ("OnPlay" or "OnUpgrade"))
    .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();

// Every member/type token referenced by the IL of the given methods.
IEnumerable<string> References(IEnumerable<MethodDefinition> methods)
{
    foreach (var method in methods)
    {
        if (method.RelativeVirtualAddress == 0) continue;
        var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes() ?? [];
        for (var offset = 0; offset < il.Length;)
        {
            ushort key = il[offset++];
            if (key == 0xfe) key = (ushort)(0xfe00 | il[offset++]);
            if (!opcodes.TryGetValue(key, out var code)) break;
            if (code.OperandType is OperandType.InlineMethod or OperandType.InlineType or OperandType.InlineTok
                or OperandType.InlineField)
                yield return sig.Token(md, BitConverter.ToInt32(il, offset));
            offset += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, offset),
                _ => 4
            };
        }
    }
}

// OnPlay plus its async state machine and closures.
IEnumerable<MethodDefinition> PlayMethods(TypeDefinitionHandle handle, TypeDefinition def)
{
    foreach (var m in def.GetMethods().Select(md.GetMethodDefinition))
        if (md.GetString(m.Name) == "OnPlay") yield return m;
    foreach (var nested in def.GetNestedTypes().Select(md.GetTypeDefinition))
    {
        var name = Name(nested);
        if (name.StartsWith("<OnPlay>", StringComparison.Ordinal) || name.StartsWith("<>c", StringComparison.Ordinal))
            foreach (var m in nested.GetMethods().Select(md.GetMethodDefinition)) yield return m;
    }
}

// Base class of each power, to recognize subclasses of the temporary stat powers.
var powerBase = types.Where(t => Ns(t.def) == PowerNs && t.def.GetDeclaringType().IsNil && !t.def.BaseType.IsNil)
    .ToDictionary(t => Name(t.def), t => sig.Token(md, MetadataTokens.GetToken(t.def.BaseType)).Split('.')[^1],
        StringComparer.Ordinal);
// Powers the native path turns into duel state (NativeDuelExecution.OwnPowerTypes).
var ownPowers = new HashSet<string>(StringComparer.Ordinal)
{
    "TemporaryStrengthPower", "TemporaryDexterityPower", "TemporaryFocusPower", "TemporaryThornsPower",
    "EnergyNextTurnPower", "DrawCardsNextTurnPower", "StarNextTurnPower", "BlockNextTurnPower", "SummonNextTurnPower",
    "VigorPower"
};
bool IsOwnPower(string power)
{
    for (var name = power; name is not null; name = powerBase.GetValueOrDefault(name))
        if (ownPowers.Contains(name)) return true;
    return false;
}

var powerHooks = types.Where(t => Ns(t.def) == PowerNs && t.def.GetDeclaringType().IsNil)
    .ToDictionary(t => Name(t.def), t => Hooks(t.def), StringComparer.Ordinal);
var powerDefs = types.Where(t => Ns(t.def) == PowerNs && t.def.GetDeclaringType().IsNil)
    .ToDictionary(t => Name(t.def), t => t.def, StringComparer.Ordinal);

// Play-script references the native duel path cannot honor yet: kill riders
// read from forecast damage, direct HP/kill commands, powers chosen at run
// time, and effects outside the duel (gold, potions, deck, enchantments).
// Mirrors NativeCardAdmission.UnsafeReference. Inside a power's own hooks,
// adjusting its own amount (non-generic ModifyAmount) is normal.
string? Unsafe(string reference, bool inPower = false) =>
    reference.Contains("WasTargetKilled", StringComparison.Ordinal) ? "kill rider" :
    Regex.IsMatch(reference, @"CreatureCmd\.(Kill|SetCurrentHp)\b") ? "direct HP or kill" :
    Regex.IsMatch(reference, inPower ? @"PowerCmd\.(Apply|FindExistingInstanceForStacking)$"
        : @"PowerCmd\.(Apply|ModifyAmount|FindExistingInstanceForStacking)$") ? "runtime power" :
    Regex.IsMatch(reference, @"(PotionCmd\.\w+|PlayerCmd\.GainGold|CardPileCmd\.RemoveFromDeck|CardCmd\.Enchant)\b")
        ? "outside the duel" : null;

var powerRef = new Regex(@"Models\.Powers\.(\w+Power)\b");

// Powers that stay hosted on the owner and are mirrored as a duel flag
// (NativeDuelExecution.DualPowerTypes).
var dualPowers = new HashSet<string>(StringComparer.Ordinal)
    { "RetainHandPower", "BarricadePower", "NoDrawPower", "NoBlockPower", "WellLaidPlansPower" };
// Hook overrides NativePowerHost drives for a hosted power (NativeCardAdmission.hostedHooks).
var hostedHooks = new HashSet<string>(StringComparer.Ordinal)
{
    "BeforeSideTurnStart", "AfterBlockCleared", "AfterSideTurnStart", "AfterSideTurnStartLate", "AfterEnergyReset",
    "AfterEnergyResetLate",
    "BeforeHandDraw", "BeforeHandDrawLate", "AfterPlayerTurnStartEarly", "AfterPlayerTurnStart", "AfterPlayerTurnStartLate",
    "BeforeSideTurnEndVeryEarly", "BeforeSideTurnEndEarly", "BeforeSideTurnEnd", "AfterSideTurnEnd", "AfterSideTurnEndLate",
    "BeforeCardPlayed", "AfterCardPlayed", "AfterCardPlayedLate",
    "ModifyDamageAdditive", "ModifyDamageMultiplicative", "ModifyBlockAdditive", "ModifyBlockMultiplicative",
    "AfterModifyingBlockAmount", "TryModifyEnergyCostInCombat", "TryModifyEnergyCostInCombatLate",
    "TryModifyStarCost", "ModifyCardPlayCount", "AfterModifyingCardPlayCount", "ModifyCardPlayResultLocation",
    "AfterModifyingCardPlayResultLocation", "TryModifyKeywordsInCombat",
    "AfterCardDrawn", "AfterShuffle", "AfterCardExhausted", "AfterCardGeneratedForCombat", "AfterBlockGained",
    "AfterEnergySpent", "AfterStarsSpent", "AfterStarsGained", "AfterOrbEvoked", "AfterCardDrawnEarly",
    "AfterDamageGiven", "AfterDamageReceived", "ModifyHandDraw", "ModifyMaxEnergy",
    "AfterApplied", "AfterRemoved", "BeforeApplied", "InitInternalData", "GetScaledAmountForMultiplayer"
};
// AfterPowerAmountChanged is delivered only for debuffs applied to the rival
// (NativeCardAdmission.debuffObservers).
var debuffObservers = new HashSet<string>(StringComparer.Ordinal) { "ViciousPower", "ShroudPower", "SleightOfFleshPower" };
// Power hooks cleared per power (NativeCardAdmission.powerHookAllowances).
var powerHookAllowances = new Dictionary<string, string[]>(StringComparer.Ordinal)
{
    ["HellraiserPower"] = ["BeforeAttack"], ["QuietusPower"] = ["BeforeAttack", "AfterAttack"],
    ["EncorePower"] = ["ShouldPlay"], ["VoidFormPower"] = ["BeforePowerAmountChanged"],
    ["GigantificationPower"] = ["BeforeAttack", "AfterAttack"],
    ["ExplosiveArrowsPower"] = ["AfterArrowImpaled"], ["YahPower"] = ["AfterArrowDislodged"],
    ["NecroMasteryPower"] = ["AfterCurrentHpChanged"]
};
// The power and its bases below PowerModel (within the Powers namespace).
IEnumerable<string> PowerChain(string power)
{
    for (var name = power; name is not null && powerDefs.ContainsKey(name); name = powerBase.GetValueOrDefault(name))
        yield return name;
}
IEnumerable<MethodDefinition> PowerMethods(string power) => PowerChain(power).SelectMany(name =>
{
    var def = powerDefs[name];
    return def.GetMethods().Select(md.GetMethodDefinition).Concat(def.GetNestedTypes()
        .Select(md.GetTypeDefinition).SelectMany(nested => nested.GetMethods().Select(md.GetMethodDefinition)));
});
var hostGaps = new Dictionary<string, string?>(StringComparer.Ordinal);
// Null when the duel handles the power: modeled, own effect, dual, or hostable.
// Hostable-looking powers the duel cannot honor (NativeCardAdmission.blockedPowers).
var blockedPowers = new Dictionary<string, string>(StringComparer.Ordinal)
{
    ["ExtraTurnPower"] = "extra turn (excluded from duels)"
};
// Powers the duel resolves itself or that change nothing in a duel
// (NativeCardAdmission.duelResolvedPowers).
var duelResolvedPowers = new HashSet<string>(StringComparer.Ordinal)
{
    "ParryPower", "SeekingEdgePower", "FanOfKnivesPower", "CrueltyPower", "AccelerantPower", "TheGambitPower", "SicEmPower",
    "RoyaltiesPower", "ForbiddenGrimoirePower", "MayhemPower", "SimpletonPower", "StampedePower",
    "ShowOffPower", "SwordSagePower", "DislikeYouPower", "ConquerorPower", "OblivionPower", "StranglePower",
    "ImpaledPower", "TheHuntPower", "SandpitPower"
};
string? PowerGap(string power) =>
    modeledPowers.Contains(power) || IsOwnPower(power) || dualPowers.Contains(power) ||
    duelResolvedPowers.Contains(power) ? null :
    blockedPowers.TryGetValue(power, out var blocked) ? blocked : HostGap(power);
string? HostGap(string power)
{
    if (hostGaps.TryGetValue(power, out var known)) return known;
    hostGaps[power] = null; // cycle guard
    var overridden = PowerChain(power).SelectMany(name => powerHooks[name]).ToArray();
    var unsupported = overridden.Where(hook => !hostedHooks.Contains(hook) &&
        !(hook == "AfterPowerAmountChanged" && debuffObservers.Contains(power)) &&
        !(powerHookAllowances.GetValueOrDefault(power)?.Contains(hook) ?? false)).Distinct().ToArray();
    string? gap = !powerDefs.ContainsKey(power) ? "unknown power" : overridden.Length == 0 ? "no hooks" :
        unsupported.Length > 0 ? "hooks " + string.Join("/", unsupported) : null;
    if (gap is null)
    {
        var refs = References(PowerMethods(power)).ToArray();
        gap = refs.Select(r => Unsafe(r, inPower: true)).OfType<string>().FirstOrDefault();
        gap ??= refs.SelectMany(r => powerRef.Matches(r).Select(m => m.Groups[1].Value)).Distinct()
            .Where(other => other != power && powerDefs.ContainsKey(other) &&
                (powerDefs[other].Attributes & TypeAttributes.Abstract) == 0)
            .Select(other => PowerGap(other) is { } inner ? $"{other}: {inner}" : null).OfType<string>().FirstOrDefault();
    }
    hostGaps[power] = gap;
    return gap;
}
var commandRef = new Regex(@"Commands\.(\w+Cmd)\.(\w+)");
// Card hooks needing no duel timing, and per-card ones (NativeCardAdmission.nativeCardHooks/cardHookAllowances).
var nativeCardHooks = new HashSet<string>(StringComparer.Ordinal)
{
    "AfterDowngraded", "OnEnqueuePlayVfx", "AddExtraArgsToDescription", "GetResultLocationForCardPlay",
    // Driven for pile cards (NativePowerHost.CardHooks).
    "BeforeHandDraw", "BeforeCardPlayed", "AfterCardPlayed", "AfterCardPlayedLate", "AfterCardDrawnEarly",
    "AfterCardDrawn", "AfterCardGeneratedForCombat", "AfterCardExhausted", "AfterCardEnteredCombat",
    "AfterArrowShot", "AfterAttack", "AfterDeath"
};
var cardHookAllowances = new Dictionary<string, string[]>(StringComparer.Ordinal)
{
    ["ChoLimbs"] = ["TryModifyEnergyCostInCombat"], ["Coda"] = ["TryModifyEnergyCostInCombat"],
    ["WahHammer"] = ["ModifyDamageMultiplicative"], ["Enthralled"] = ["ShouldPlay"],
    ["Bombardment"] = ["AfterAutoPrePlayPhaseEnteredEarly"],
    ["HowlFromBeyond"] = ["AfterAutoPostPlayPhaseEntered"], ["IAmInvincible"] = ["AfterAutoPostPlayPhaseEntered"],
    ["Beckon"] = ["OnTurnEndInHand"], ["Toxic"] = ["OnTurnEndInHand"], ["EpicRetrieval"] = ["AfterArrowDislodged"]
};
// Cards excluded from duels by ruling (DuelCardExclusions; co-op cards are read from coverage).
var excludedCards = new HashSet<string>(StringComparer.Ordinal) { "Judgement", "DeprecatedCard", "MadScience", "TheHangedMan" };
// Unsafe reasons specific cards are cleared for (NativeCardAdmission.unsafeAllowances).
var unsafeAllowances = new Dictionary<string, string[]>(StringComparer.Ordinal)
{
    ["Feed"] = ["kill rider"], ["Sunder"] = ["kill rider"], ["KnockoutBlow"] = ["kill rider"],
    ["HandOfGreed"] = ["kill rider", "outside the duel"], ["Timber"] = ["kill rider"], ["EchoingSlash"] = ["kill rider"],
    ["BoneShards"] = ["direct HP or kill"], ["Sacrifice"] = ["direct HP or kill"], ["Misery"] = ["runtime power"],
    ["Alchemize"] = ["outside the duel"], ["BladeOfInk"] = ["outside the duel"],
    ["TheHunt"] = ["kill rider"], ["FranticEscape"] = ["runtime power"]
};
var rows = new List<Row>();
foreach (var (handle, def) in types)
{
    if (Ns(def) != CardNs || !def.GetDeclaringType().IsNil || (def.Attributes & TypeAttributes.Abstract) != 0)
        continue;
    var full = $"{CardNs}.{Name(def)}";
    if (!coverage.TryGetValue(full, out var info)) continue;
    var refs = References(PlayMethods(handle, def)).ToArray();
    var powers = refs.SelectMany(r => powerRef.Matches(r).Select(m => m.Groups[1].Value))
        .Distinct().OrderBy(p => p, StringComparer.Ordinal).ToArray();
    var commands = refs.SelectMany(r => commandRef.Matches(r).Select(m => $"{m.Groups[1].Value}.{m.Groups[2].Value}"))
        .Distinct().OrderBy(c => c, StringComparer.Ordinal).ToArray();
    var cardHooks = Hooks(def).Where(hook => !nativeCardHooks.Contains(hook) &&
        !(cardHookAllowances.GetValueOrDefault(Name(def))?.Contains(hook) ?? false)).ToArray();
    // Abstract bases (e.g. TemporaryStrengthPower) are referenced through their subclasses.
    var unmodeled = powers.Where(p => !(powerDefs.TryGetValue(p, out var pd) &&
        (pd.Attributes & TypeAttributes.Abstract) != 0) && PowerGap(p) is not null).ToArray();
    var type = info.GetProperty("type").GetString()!;
    var gaps = new List<string>();
    if (cardHooks.Length > 0) gaps.Add("card hooks: " + string.Join(", ", cardHooks));
    if (unmodeled.Length > 0)
        gaps.Add("unmodeled powers: " + string.Join(", ", unmodeled.Select(p => $"{p} ({PowerGap(p)})")));
    // X cost is handled by the native path (NativeCardAdmission); no gap.
    if (info.GetProperty("multiplayer").GetString() == "MultiplayerOnly" || excludedCards.Contains(Name(def)))
        continue; // Excluded from 1v1 duels (DuelCardExclusions).
    var allowed = unsafeAllowances.GetValueOrDefault(Name(def)) ?? [];
    var unsafeRefs = refs.Select(r => Unsafe(r)).OfType<string>().Where(reason => !allowed.Contains(reason))
        // Co-op cards that target another player have no legal target in a duel.
        .Concat(info.GetProperty("target").GetString() == "AnyAlly" ? ["ally target"] : [])
        .Distinct().OrderBy(u => u, StringComparer.Ordinal).ToArray();
    if (unsafeRefs.Length > 0) gaps.Add("unsafe: " + string.Join(", ", unsafeRefs));
    var family = cardHooks.Length > 0 ? "A. Card hooks" :
        type == "Power" && unmodeled.Length > 0 ? "B. Power cards" :
        unmodeled.Length > 0 ? "C. Unmodeled powers" :
        unsafeRefs.Length > 0 ? "E. Unsafe commands" : "F. Play script only";
    rows.Add(new Row(info.GetProperty("id").GetString()!, info.GetProperty("name").GetString()!, type,
        info.GetProperty("pool").GetString()!, info.GetProperty("rarity").GetString()!,
        info.GetProperty("supported").GetBoolean(), info.GetProperty("captured").GetBoolean(),
        info.GetProperty("reason").ValueKind == JsonValueKind.String ? info.GetProperty("reason").GetString() : null,
        family, gaps.ToArray(), cardHooks, powers,
        powers.ToDictionary(p => p, p => powerHooks.GetValueOrDefault(p) ?? []), commands));
}

rows.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
File.WriteAllText(args[2], JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
File.WriteAllText(args[3], Markdown(rows, coverage.Count));
Console.WriteLine($"census: {rows.Count} cards; " + string.Join("; ",
    rows.Where(r => !r.PreviouslySupported && r.Reason?.StartsWith("Excluded") != true)
        .GroupBy(r => r.Family).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
return 0;

static string Markdown(List<Row> rows, int catalog)
{
    var todo = rows.Where(r => !r.PreviouslySupported && r.Reason?.StartsWith("Excluded") != true).ToList();
    var sb = new StringBuilder();
    sb.AppendLine("# Card census");
    sb.AppendLine();
    sb.AppendLine("Generated by `tools/CardCensus` from the installed `sts2.dll` and the Nov 25 coverage export.");
    sb.AppendLine("It classifies each card the old rules did not support by what the duel needs before the");
    sb.AppendLine("card resolves completely through native play. Multiplayer-only (co-op) cards are excluded");
    sb.AppendLine("from 1v1 duels and omitted. Regenerate rather than edit by hand.");
    sb.AppendLine();
    sb.AppendLine($"Catalog: {catalog} cards. Census rows: {rows.Count}. Previously unsupported (excluding the rules");
    sb.AppendLine($"exclusions): {todo.Count}.");
    sb.AppendLine();
    sb.AppendLine("A card lands in the first family that applies: A card hooks, B power cards whose power");
    sb.AppendLine("is not handled, C other cards with unhandled powers, E unsafe commands, F admissible now.");
    sb.AppendLine("A power is handled when the snapshot models it, the duel turns it into its own state, it is");
    sb.AppendLine("a dual flag (RetainHand, Barricade, NoDraw, NoBlock), or it can be hosted: it overrides only");
    sb.AppendLine("the turn/card-play hooks NativePowerHost drives and everything it references is handled.");
    sb.AppendLine("(Family D, X cost, is handled by the native path and no longer a gap.)");
    sb.AppendLine();
    sb.AppendLine("| Family | Cards |");
    sb.AppendLine("|---|---|");
    foreach (var g in todo.GroupBy(r => r.Family).OrderBy(g => g.Key))
        sb.AppendLine($"| {g.Key} | {g.Count()} |");
    sb.AppendLine();

    sb.AppendLine("## Card hooks by frequency (family A)");
    sb.AppendLine();
    sb.AppendLine("Cards that override each hook. A card can need several hooks.");
    sb.AppendLine();
    sb.AppendLine("| Hook | Cards |");
    sb.AppendLine("|---|---|");
    foreach (var g in todo.SelectMany(r => r.CardHooks.Select(h => (h, r))).GroupBy(x => x.h)
                 .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
        sb.AppendLine($"| `{g.Key}` | {g.Count()} |");
    sb.AppendLine();

    sb.AppendLine("## Unmodeled powers by frequency (families B and C)");
    sb.AppendLine();
    sb.AppendLine("Powers referenced by play scripts that the duel does not handle yet, with the power's own");
    sb.AppendLine("overridden hooks and why it cannot be hosted.");
    sb.AppendLine();
    sb.AppendLine("| Power | Cards | Power hooks | Not hostable because |");
    sb.AppendLine("|---|---|---|---|");
    foreach (var g in todo.Where(r => r.Family is "B. Power cards" or "C. Unmodeled powers")
                 .SelectMany(r => r.Gaps.Where(x => x.StartsWith("unmodeled powers: ", StringComparison.Ordinal))
                     .SelectMany(x => x["unmodeled powers: ".Length..].Split(", ")).Select(p => (p, r)))
                 .GroupBy(x => x.p).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
    {
        var name = g.Key.Split(" (")[0];
        var why = g.Key.Length > name.Length ? g.Key[(name.Length + 2)..^1] : "";
        var hooks = g.First().r.PowerHooks.GetValueOrDefault(name) ?? [];
        sb.AppendLine($"| `{name}` | {g.Count()} | {(hooks.Length == 0 ? "none" : string.Join(", ", hooks))} | {why} |");
    }
    sb.AppendLine();

    foreach (var g in todo.GroupBy(r => r.Family).OrderBy(g => g.Key))
    {
        sb.AppendLine($"## {g.Key} ({g.Count()})");
        sb.AppendLine();
        sb.AppendLine("| Card | Type | Pool | Gaps |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var r in g.OrderBy(r => r.Pool, StringComparer.Ordinal).ThenBy(r => r.Id, StringComparer.Ordinal))
            sb.AppendLine($"| {r.Name} (`{r.Id}`) | {r.Type} | {r.Pool.Replace("_CARD_POOL", "")} | " +
                $"{(r.Gaps.Length == 0 ? "none" : string.Join("; ", r.Gaps))} |");
        sb.AppendLine();
    }
    return sb.ToString();
}

record Row(string Id, string Name, string Type, string Pool, string Rarity, bool PreviouslySupported,
    bool Captured, string? Reason, string Family, string[] Gaps, string[] CardHooks, string[] Powers,
    Dictionary<string, string[]> PowerHooks, string[] Commands);

sealed class SignatureNames : ISignatureTypeProvider<string, object?>
{
    public string GetArrayType(string element, ArrayShape shape) => element + "[]";
    public string GetByReferenceType(string element) => element + "&";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fn";
    public string GetGenericInstantiation(string generic, ImmutableArray<string> args) =>
        generic + "<" + string.Join(", ", args) + ">";
    public string GetGenericMethodParameter(object? context, int index) => "!!" + index;
    public string GetGenericTypeParameter(object? context, int index) => "!" + index;
    public string GetModifiedType(string modifier, string unmodified, bool required) => unmodified;
    public string GetPinnedType(string element) => element;
    public string GetPointerType(string element) => element + "*";
    public string GetPrimitiveType(PrimitiveTypeCode code) => code.ToString();
    public string GetSZArrayType(string element) => element + "[]";
    public string GetTypeFromDefinition(MetadataReader m, TypeDefinitionHandle h, byte kind)
    {
        var t = m.GetTypeDefinition(h);
        return m.GetString(t.Namespace) + "." + m.GetString(t.Name);
    }
    public string GetTypeFromReference(MetadataReader m, TypeReferenceHandle h, byte kind)
    {
        var t = m.GetTypeReference(h);
        return m.GetString(t.Namespace) + "." + m.GetString(t.Name);
    }
    public string GetTypeFromSpecification(MetadataReader m, object? context, TypeSpecificationHandle h, byte kind) =>
        m.GetTypeSpecification(h).DecodeSignature(this, context);

    public string Token(MetadataReader m, int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        switch (handle.Kind)
        {
            case HandleKind.TypeReference: return GetTypeFromReference(m, (TypeReferenceHandle)handle, 0);
            case HandleKind.TypeDefinition: return GetTypeFromDefinition(m, (TypeDefinitionHandle)handle, 0);
            case HandleKind.TypeSpecification: return GetTypeFromSpecification(m, null, (TypeSpecificationHandle)handle, 0);
            case HandleKind.MemberReference:
                var member = m.GetMemberReference((MemberReferenceHandle)handle);
                return Token(m, MetadataTokens.GetToken(member.Parent)) + "." + m.GetString(member.Name);
            case HandleKind.MethodDefinition:
                var method = m.GetMethodDefinition((MethodDefinitionHandle)handle);
                return GetTypeFromDefinition(m, method.GetDeclaringType(), 0) + "." + m.GetString(method.Name);
            case HandleKind.FieldDefinition:
                var field = m.GetFieldDefinition((FieldDefinitionHandle)handle);
                return GetTypeFromDefinition(m, field.GetDeclaringType(), 0) + "." + m.GetString(field.Name);
            case HandleKind.MethodSpecification:
                var spec = m.GetMethodSpecification((MethodSpecificationHandle)handle);
                return Token(m, MetadataTokens.GetToken(spec.Method)) + "<" +
                    string.Join(", ", spec.DecodeSignature(this, null)) + ">";
            default: return handle.Kind.ToString();
        }
    }
}

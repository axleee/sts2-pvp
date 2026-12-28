using System.Reflection;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace StsPvp;

/// <summary>
/// The numbers and flags a run keeps on a relic or card (the game's [SavedProperty] values: Girya's
/// lifts, Pen Nib's count, a used Lizard Tail, a grown Genetic Algorithm), as "Name=1;Other=0". They
/// travel with a Blitz loadout, and back into the run with what the duel changed.
/// </summary>
internal static class SavedState
{
    /// <summary>The model's values, or null when it is as new.</summary>
    internal static string? Read(AbstractModel model)
    {
        var state = Full(model);
        return state.Length == 0 || state == Full(ModelDb.GetById<AbstractModel>(model.Id)) ? null : state;
    }

    internal static string Full(AbstractModel model) => string.Join(';', Properties(model)
        .Select(property => $"{property.Name}={System.Convert.ToInt32(property.GetValue(model))}"));

    /// <summary>Gives a mutable model those values. Unknown names and bad numbers (the text comes from the other PC) are ignored.</summary>
    internal static void Fill(AbstractModel model, string? state)
    {
        if (string.IsNullOrEmpty(state))
            return;
        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in state.Split(';').Select(item => item.Split('=')))
            if (pair.Length == 2 && int.TryParse(pair[1], out var value))
                values[pair[0]] = value;
        foreach (var property in Properties(model))
            if (values.TryGetValue(property.Name, out var value))
                property.SetValue(model, property.PropertyType.IsEnum ? Enum.ToObject(property.PropertyType, value)
                    : property.PropertyType == typeof(bool) ? value != 0 : value);
    }

    internal static bool Has(string? state, string name) => state?.Split(';').Contains(name + "=1") == true;

    private static IEnumerable<PropertyInfo> Properties(AbstractModel model) =>
        model.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(property => property.GetCustomAttribute<SavedPropertyAttribute>() is not null && property.CanWrite &&
                (property.PropertyType == typeof(int) || property.PropertyType == typeof(bool) || property.PropertyType.IsEnum))
            .OrderBy(property => property.GetCustomAttribute<SavedPropertyAttribute>()!.order)
            .ThenBy(property => property.Name, StringComparer.Ordinal);
}

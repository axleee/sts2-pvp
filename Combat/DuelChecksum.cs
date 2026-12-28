using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace StsPvp.Combat;

public sealed partial class Duel
{
    /// <summary>
    /// Canonical text of the complete engine state: one "path=value" line per field, reached by
    /// reflection over this duel (both players, piles, offense, seeded random state ...). Two PCs
    /// running the same duel in lockstep must produce identical dumps; a diff names the field.
    /// </summary>
    public string StateDump()
    {
        var writer = new StateWriter();
        writer.Write("duel", this, 0);
        return writer.ToString();
    }

    /// <summary>SHA-256 (first 16 hex digits) of <see cref="StateDump"/>.</summary>
    public string StateChecksum() => StateWriter.Hash(StateDump());

    private sealed class StateWriter
    {
        private const int MaxDepth = 24;
        private readonly StringBuilder text = new();
        private readonly HashSet<object> path = new(ReferenceEqualityComparer.Instance);

        public static string Hash(string dump) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dump)))[..16];

        public override string ToString() => text.ToString();

        public void Write(string name, object? value, int depth)
        {
            switch (value)
            {
                case null:
                    Line(name, "null");
                    return;
                case string s:
                    Line(name, s.Replace("\n", "\\n"));
                    return;
                case Enum e:
                    Line(name, e.ToString());
                    return;
                case IFormattable f when value.GetType().IsPrimitive || value is decimal:
                    Line(name, f.ToString(null, CultureInfo.InvariantCulture));
                    return;
                case bool b:
                    Line(name, b ? "true" : "false");
                    return;
                case char c:
                    Line(name, ((int)c).ToString(CultureInfo.InvariantCulture));
                    return;
                case Delegate or Type or DuelSetup:
                    return;
            }
            if (depth > MaxDepth)
                throw new InvalidOperationException($"State dump too deep at {name}.");
            var type = value.GetType();
            var reference = !type.IsValueType;
            if (reference && !path.Add(value))
            {
                Line(name, "<cycle>");
                return;
            }
            try
            {
                if (value is IDictionary dictionary)
                {
                    var entries = dictionary.Keys.Cast<object>()
                        .Select(key => (Key: Format(key), Value: dictionary[key]))
                        .OrderBy(entry => entry.Key, StringComparer.Ordinal).ToList();
                    Line(name + ".Count", entries.Count.ToString(CultureInfo.InvariantCulture));
                    foreach (var (key, item) in entries)
                        Write($"{name}[{key}]", item, depth + 1);
                    return;
                }
                if (value is IEnumerable sequence)
                {
                    var items = sequence.Cast<object?>().ToList();
                    // Sets have no meaningful order; lists and arrays do.
                    var unordered = type.GetInterfaces().Any(contract =>
                        contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(ISet<>));
                    if (unordered)
                        items = items.OrderBy(Format, StringComparer.Ordinal).ToList();
                    Line(name + ".Count", items.Count.ToString(CultureInfo.InvariantCulture));
                    for (var index = 0; index < items.Count; index++)
                        Write($"{name}[{index}]", items[index], depth + 1);
                    return;
                }
                foreach (var field in Fields(type))
                    Write($"{name}.{Clean(field.Name)}", field.GetValue(value), depth + 1);
            }
            finally
            {
                if (reference)
                    path.Remove(value);
            }
        }

        private static string Format(object? value)
        {
            var writer = new StateWriter();
            writer.Write("", value, 0);
            return writer.ToString();
        }

        private void Line(string name, string value) => text.Append(name).Append('=').Append(value).Append('\n');

        private static IEnumerable<FieldInfo> Fields(Type type)
        {
            var fields = new List<FieldInfo>();
            for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
                fields.AddRange(current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.DeclaredOnly));
            return fields.OrderBy(field => field.Name, StringComparer.Ordinal);
        }

        // "<Health>k__BackingField" -> "Health"
        private static string Clean(string field) =>
            field.StartsWith('<') && field.IndexOf('>') is var end and > 0 ? field[1..end] : field;
    }
}

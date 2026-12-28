using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.Core.Saves;

namespace StsPvp;

// The PvP game runs with a private profile. With Steam on, the native save manager would sync that
// profile with the player's Steam Cloud saves (and upload it when cloud sync is off for the app).
// Mods initialize after settings load and before the cloud sync, so the cloud store is detached here
// and every Steam remote-storage write is refused as a second line of defense.
internal static class SteamCloudGuard
{
    private static readonly string[] Mutations =
    [
        "WriteFile", "WriteFileAsync", "DeleteFile", "RenameFile", "ForgetFile", "CreateDirectory",
        "DeleteDirectory", "DeleteTemporaryFiles", "SetLastModifiedTime"
    ];

    private static bool warned;

    internal static void Install(Harmony harmony)
    {
        foreach (var method in typeof(SteamRemoteSaveStore).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (!Mutations.Contains(method.Name))
                continue;
            var prefix = method.ReturnType == typeof(Task) ? nameof(RefuseAsync) : nameof(Refuse);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(SteamCloudGuard), prefix));
        }

        var detached = Detach(SaveManager.Instance, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));
        var remaining = CountCloudStores(SaveManager.Instance, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));
        if (remaining > 0)
            GD.PushError($"[PvP Test] {remaining} Steam Cloud save stores are still attached; their writes are refused.");
        GD.Print($"[PvP Test] Steam Cloud detached ({detached} stores)");
    }

    private static bool Refuse(MethodBase __originalMethod)
    {
        Warn(__originalMethod);
        return false;
    }

    private static bool RefuseAsync(MethodBase __originalMethod, ref Task __result)
    {
        Warn(__originalMethod);
        __result = Task.CompletedTask;
        return false;
    }

    private static void Warn(MethodBase method)
    {
        if (warned)
            return;
        warned = true;
        GD.PushError($"[PvP Test] Refused a Steam Cloud write ({method.Name}).");
    }

    // Replaces every CloudSaveStore reachable from the save manager with its local store.
    private static int Detach(object node, int depth, HashSet<object> seen)
    {
        if (!seen.Add(node))
            return 0;
        var count = 0;
        foreach (var field in InstanceFields(node.GetType()))
        {
            var value = field.GetValue(node);
            if (value is CloudSaveStore cloud)
            {
                field.SetValue(node, cloud.LocalStore);
                count++;
            }
            else if (value is not null && depth < 3 && IsGameObject(value))
                count += Detach(value, depth + 1, seen);
        }
        return count;
    }

    private static int CountCloudStores(object node, int depth, HashSet<object> seen)
    {
        if (!seen.Add(node))
            return 0;
        var count = 0;
        foreach (var field in InstanceFields(node.GetType()))
        {
            var value = field.GetValue(node);
            if (value is ICloudSaveStore)
                count++;
            else if (value is not null && depth < 3 && IsGameObject(value))
                count += CountCloudStores(value, depth + 1, seen);
        }
        return count;
    }

    private static IEnumerable<FieldInfo> InstanceFields(Type type)
    {
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
            foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                yield return field;
    }

    private static bool IsGameObject(object value) =>
        !value.GetType().IsValueType && value.GetType().Assembly == typeof(SaveManager).Assembly;
}

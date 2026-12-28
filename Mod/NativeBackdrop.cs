using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;

namespace StsPvp;

// Choose the stage once. The native room positions each new instance.
internal sealed class NativeBackdrop
{
    private readonly BackgroundAssets? assets;

    private NativeBackdrop(string id, BackgroundAssets? assets)
    {
        Id = id;
        this.assets = assets;
    }

    internal string Id { get; }

    internal void AttachTo(NCombatRoom room)
    {
        if (assets is null)
            return;
        var background = NCombatBackground.Create(assets);
        room.GetNode<Control>("%BgContainer").AddChild(background);
        room.SetMeta("StageId", Id);
    }

    internal static NativeBackdrop Pick(ulong? seed = null)
    {
        var rng = new Rng(seed ?? (ulong)System.Random.Shared.NextInt64());
        var acts = ModelDb.Acts.Where(act => ResourceLoader.Exists(act.BackgroundScenePath)).ToList();
        while (acts.Count > 0)
        {
            var index = rng.NextInt(acts.Count);
            var act = acts[index];
            acts.RemoveAt(index);
            try
            {
                return new NativeBackdrop(act.Id.Entry, act.GenerateBackgroundAssets(rng));
            }
            catch (Exception error)
            {
                GD.PushWarning($"[PvP Test] Could not choose {act.Id.Entry} arena layers: {error.Message}");
            }
        }
        return new NativeBackdrop("fallback", null);
    }
}

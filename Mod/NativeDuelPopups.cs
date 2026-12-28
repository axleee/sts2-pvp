using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.HoverTips;

namespace StsPvp;

// The game keeps its inspectors and keyword tips outside NRun. In a normal
// fight those hosts render above the room. The debug menu's separate canvas
// has to preserve that ordering as well as native input and focus.
internal sealed class NativeDuelPopups : IDisposable
{
    private static readonly AccessTools.FieldRef<NGame, Control> InspectionContainer =
        AccessTools.FieldRefAccess<NGame, Control>("_inspectionContainer");
    private readonly CanvasLayer layer;
    private readonly (Node Node, Node Parent, int Index)[] homes;

    internal static bool IsInspecting => NGame.Instance?.InspectCardScreen?.Visible == true ||
        NGame.Instance?.InspectRelicScreen?.Visible == true;

    internal NativeDuelPopups(Control room)
    {
        var game = NGame.Instance!;
        var arenaLayer = room.GetCanvasLayerNode();
        layer = new CanvasLayer { Name = "DuelInspectorsAndTips", Layer = arenaLayer.Layer + 1 };
        arenaLayer.AddChild(layer);
        Node[] hosts = [InspectionContainer(game), game.HoverTipsContainer
            ?? throw new InvalidOperationException("The game has no keyword tip container.")];
        homes = hosts.Select(host => (host, host.GetParent(), host.GetIndex())).ToArray();
        foreach (var host in hosts)
            host.Reparent(layer, false);
    }

    internal static bool CloseInspector()
    {
        if (NGame.Instance?.InspectCardScreen is { Visible: true } card)
        {
            card.Close();
            return true;
        }
        if (NGame.Instance?.InspectRelicScreen is { Visible: true } relic)
        {
            relic.Close();
            return true;
        }
        return false;
    }

    public void Dispose()
    {
        if (CloseInspector())
        {
            NGame.Instance!.InspectCardScreen?.Hide();
            NGame.Instance.InspectRelicScreen?.Hide();
        }
        NHoverTipSet.Clear();
        foreach (var home in homes.OrderBy(home => home.Index))
        {
            if (GodotObject.IsInstanceValid(home.Parent) && GodotObject.IsInstanceValid(home.Node))
            {
                home.Node.Reparent(home.Parent, false);
                home.Parent.MoveChild(home.Node, Math.Min(home.Index, home.Parent.GetChildCount() - 1));
            }
        }
        layer.QueueFree();
    }
}

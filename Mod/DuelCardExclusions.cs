using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace StsPvp;

internal static class DuelCardExclusions
{
    // Co-op cards (decided 2026-11-27): excluded from 1v1 duels. Revisit if the
    // test grows beyond two players.
    private static readonly Lazy<HashSet<string>> multiplayerOnly = new(() =>
        ModelDb.AllCards.Where(model => model.MultiplayerConstraint == CardMultiplayerConstraint.MultiplayerOnly)
            .Select(model => model.Id.Entry).ToHashSet(StringComparer.Ordinal));

    // Whistle is the only card that applies Stun in the installed v0.115.0 catalog.
    // Keep native IDs here so changing the display language cannot change the duel pool.
    internal static string? Reason(string cardId) => cardId switch
    {
        "EXPOSE" => "Expose is excluded from duels.",
        "WHISTLE" => "Stun is excluded from duels.",
        // decided 2026-11-27: an execute; and the game's placeholder for removed cards.
        "JUDGEMENT" => "Judgement is excluded from duels.",
        "DEPRECATED_CARD" => "Deprecated Card is a placeholder, not a duel card.",
        // Built by the Tinker Time event, which sets its type; it has no standalone form.
        "MAD_SCIENCE" => "Mad Science needs the Tinker Time event.",
        // decided 2026-11-28: an extra turn has no meaning in a simultaneous duel.
        "THE_HANGED_MAN" => "The Hanged Man (extra turn) is excluded from duels.",
        _ when multiplayerOnly.Value.Contains(cardId) => "Multiplayer-only cards are excluded from 1v1 duels.",
        _ => null
    };
}
